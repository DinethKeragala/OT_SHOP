using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using IdentityService.Application;
using IdentityService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace IdentityService.IntegrationTests;

[Collection(IdentityApiCollection.Name)]
public sealed class AuthApiTests(IdentityApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<HttpResponseMessage> RegisterAsync(string email, string password = IdentityApiFactory.Password) =>
        await _client.PostAsJsonAsync("/api/auth/register", new { email, password });

    private async Task<HttpResponseMessage> LoginAsync(string email, string password = IdentityApiFactory.Password) =>
        await _client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private async Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        await _client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

    private async Task<TokenResponse> RegisterAndLoginAsync(string email)
    {
        (await RegisterAsync(email)).EnsureSuccessStatusCode();
        var login = await LoginAsync(email);
        login.EnsureSuccessStatusCode();
        return (await login.Content.ReadFromJsonAsync<TokenResponse>())!;
    }

    private async Task<HttpResponseMessage> GetMeAsync(string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/users/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await _client.SendAsync(request);
    }

    [Fact]
    public async Task Register_login_me_and_refresh()
    {
        var email = IdentityApiFactory.NewEmail("alice");

        var register = await RegisterAsync(email);
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        var user = await register.Content.ReadFromJsonAsync<UserResponse>();
        Assert.Equal(email, user!.Email);
        Assert.Equal([Roles.Customer], user.Roles);
        Assert.Equal($"/api/users/{user.Id}", register.Headers.Location!.AbsolutePath);

        var login = await LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var tokens = await login.Content.ReadFromJsonAsync<TokenResponse>();
        Assert.Equal("Bearer", tokens!.TokenType);
        Assert.Equal(15 * 60, tokens.ExpiresIn);
        Assert.False(string.IsNullOrEmpty(tokens.RefreshToken));

        var me = await GetMeAsync(tokens.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(user.Id, (await me.Content.ReadFromJsonAsync<UserResponse>())!.Id);

        var refresh = await RefreshAsync(tokens.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var refreshed = await refresh.Content.ReadFromJsonAsync<TokenResponse>();
        Assert.NotEqual(tokens.RefreshToken, refreshed!.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, (await GetMeAsync(refreshed.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Registering_an_email_twice_is_a_conflict_whatever_the_case()
    {
        var email = IdentityApiFactory.NewEmail("dup");
        (await RegisterAsync(email)).EnsureSuccessStatusCode();

        var again = await RegisterAsync(email.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task A_weak_password_is_rejected_with_field_errors()
    {
        var response = await RegisterAsync(IdentityApiFactory.NewEmail(), "short");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("errors").TryGetProperty("password", out _));
    }

    [Fact]
    public async Task An_invalid_email_is_rejected()
    {
        var response = await RegisterAsync("not-an-email");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_get_the_same_401()
    {
        var email = IdentityApiFactory.NewEmail();
        (await RegisterAsync(email)).EnsureSuccessStatusCode();

        var wrongPassword = await LoginAsync(email, "Wr0ngPassword");
        var unknownEmail = await LoginAsync(IdentityApiFactory.NewEmail());

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        Assert.Equal(
            (await wrongPassword.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString(),
            (await unknownEmail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        var email = IdentityApiFactory.NewEmail("locked");
        (await RegisterAsync(email)).EnsureSuccessStatusCode();

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, "Wr0ngPassword")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email)).StatusCode);
    }

    [Fact]
    public async Task Reusing_a_rotated_refresh_token_revokes_the_whole_family()
    {
        var first = await RegisterAndLoginAsync(IdentityApiFactory.NewEmail());
        var second = (await (await RefreshAsync(first.RefreshToken)).Content.ReadFromJsonAsync<TokenResponse>())!;

        var replay = await RefreshAsync(first.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        // The legitimate successor is now revoked too: whoever holds it must log in again.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(second.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_with_an_unknown_token_is_401()
    {
        var response = await RefreshAsync("not-a-real-token");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_with_an_expired_token_is_401()
    {
        var tokens = await RegisterAndLoginAsync(IdentityApiFactory.NewEmail());
        await using (var db = factory.CreateDbContext())
        {
            await db.RefreshTokens
                .Where(t => t.TokenHash == TokenService.Hash(tokens.RefreshToken))
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token_and_can_be_repeated()
    {
        var tokens = await RegisterAndLoginAsync(IdentityApiFactory.NewEmail());

        var logout = await _client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = tokens.RefreshToken });
        var again = await _client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = tokens.RefreshToken });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Me_without_a_token_or_with_a_forged_token_is_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/users/me")).StatusCode);

        using var otherKey = SigningKey.Generate();
        var forged = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "otshop-identity",
            Audience = "otshop-api",
            Claims = new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["role"] = Roles.Admin },
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = otherKey.Credentials,
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetMeAsync(forged)).StatusCode);
    }

    [Fact]
    public async Task Access_tokens_verify_against_the_published_JWKS()
    {
        var tokens = await RegisterAndLoginAsync(IdentityApiFactory.NewEmail());

        var discovery = await _client.GetFromJsonAsync<JsonElement>("/.well-known/openid-configuration");
        Assert.Equal("otshop-identity", discovery.GetProperty("issuer").GetString());
        var jwksUri = new Uri(discovery.GetProperty("jwks_uri").GetString()!);

        var jwks = new JsonWebKeySet(await _client.GetStringAsync(jwksUri.PathAndQuery));
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(tokens.AccessToken, new TokenValidationParameters
        {
            ValidIssuer = "otshop-identity",
            ValidAudience = "otshop-api",
            IssuerSigningKeys = jwks.GetSigningKeys(),
        });

        Assert.True(result.IsValid, result.Exception?.Message);
    }
}
