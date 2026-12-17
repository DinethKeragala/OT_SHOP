using IdentityService.Application;
using IdentityService.Domain;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace IdentityService.UnitTests;

public sealed class TokenServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private readonly SigningKey _key = SigningKey.Generate();
    private readonly JwtOptions _options = new()
    {
        Issuer = "otshop-identity",
        Audience = "otshop-api",
        AccessTokenLifetime = TimeSpan.FromMinutes(15),
    };

    private readonly AppUser _user = new() { Id = Guid.NewGuid(), Email = "alice@example.com", UserName = "alice@example.com" };

    private TokenService Service() => new(_key, Options.Create(_options), new TestClock(Now));

    [Fact]
    public void Access_token_carries_subject_email_roles_issuer_and_audience()
    {
        var token = new JsonWebToken(Service().CreateAccessToken(_user, [Roles.Customer, Roles.Admin]).Value);

        Assert.Equal(_user.Id.ToString(), token.Subject);
        Assert.Equal("alice@example.com", token.GetClaim(TokenService.ClaimNames.Email).Value);
        Assert.Equal([Roles.Admin, Roles.Customer], token.Claims.Where(c => c.Type == TokenService.ClaimNames.Role).Select(c => c.Value).Order());
        Assert.Equal("otshop-identity", token.Issuer);
        Assert.Equal(["otshop-api"], token.Audiences);
        Assert.False(string.IsNullOrEmpty(token.Id)); // jti
    }

    [Fact]
    public void Access_token_expires_after_the_configured_lifetime()
    {
        var issued = Service().CreateAccessToken(_user, [Roles.Customer]);
        var token = new JsonWebToken(issued.Value);

        Assert.Equal(Now.UtcDateTime.AddMinutes(15), issued.ExpiresAt);
        Assert.Equal(issued.ExpiresAt, token.ValidTo);
        Assert.Equal(Now.UtcDateTime, token.IssuedAt);
    }

    [Fact]
    public async Task Access_token_is_RS256_signed_and_verifies_with_the_public_key_only()
    {
        var value = Service().CreateAccessToken(_user, [Roles.Customer]).Value;
        var token = new JsonWebToken(value);
        Assert.Equal(SecurityAlgorithms.RsaSha256, token.Alg);
        Assert.Equal(_key.KeyId, token.Kid);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(value, new TokenValidationParameters
        {
            ValidIssuer = "otshop-identity",
            ValidAudience = "otshop-api",
            IssuerSigningKey = _key.PublicKey,
            ValidateLifetime = false, // the test clock is fixed in the past
        });
        Assert.True(result.IsValid, result.Exception?.Message);
    }

    [Fact]
    public async Task Access_token_does_not_verify_with_another_key()
    {
        using var other = SigningKey.Generate();
        var value = Service().CreateAccessToken(_user, [Roles.Customer]).Value;

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(value, new TokenValidationParameters
        {
            ValidIssuer = "otshop-identity",
            ValidAudience = "otshop-api",
            IssuerSigningKey = other.PublicKey,
            ValidateLifetime = false,
        });
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Refresh_tokens_are_random_and_only_their_hash_is_kept()
    {
        var (first, firstHash) = TokenService.CreateRefreshToken();
        var (second, _) = TokenService.CreateRefreshToken();

        Assert.NotEqual(first, second);
        Assert.NotEqual(first, firstHash);
        Assert.Equal(firstHash, TokenService.Hash(first));
        Assert.Matches("^[0-9a-f]{64}$", firstHash);
    }

    public void Dispose() => _key.Dispose();
}
