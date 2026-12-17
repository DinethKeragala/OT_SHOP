using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace TestSupport;

/// <summary>
/// Plays IdentityService in integration tests: a throwaway RSA key, and access tokens signed with it in the same
/// shape IdentityService issues (ADR-0013). The service under test is given only the public key.
/// </summary>
public sealed class TestTokens : IDisposable
{
    public const string Issuer = "otshop-identity";
    public const string Audience = "otshop-api";

    private static readonly JsonWebTokenHandler Handler = new();
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly SigningCredentials _credentials;

    public TestTokens()
    {
        var key = new RsaSecurityKey(_rsa) { KeyId = "test-key" };
        _credentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256);
    }

    public string PublicKeyPem => _rsa.ExportSubjectPublicKeyInfoPem();

    /// <summary>Points the service at this key instead of a running IdentityService.</summary>
    public void Configure(IWebHostBuilder builder)
    {
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Jwt:Authority", "");
        builder.UseSetting("Jwt:PublicKeyPem", PublicKeyPem);
    }

    public string Create(Guid userId, string email, params string[] roles) =>
        Create(userId, email, roles, DateTime.UtcNow.AddMinutes(15), _credentials);

    public string Customer(Guid? userId = null) =>
        Create(userId ?? Guid.NewGuid(), $"customer-{Guid.NewGuid():N}@example.com", Roles.Customer);

    public string Admin() => Create(Guid.NewGuid(), "admin@example.com", Roles.Customer, Roles.Admin);

    public string Expired() =>
        Create(Guid.NewGuid(), "late@example.com", [Roles.Customer], DateTime.UtcNow.AddMinutes(-5), _credentials);

    /// <summary>A well-formed token signed with a key the service does not know.</summary>
    public static string Forged()
    {
        using var rsa = RSA.Create(2048);
        return Create(Guid.NewGuid(), "mallory@example.com", [Roles.Admin], DateTime.UtcNow.AddMinutes(15),
            new SigningCredentials(new RsaSecurityKey(rsa), SecurityAlgorithms.RsaSha256));
    }

    private static string Create(Guid userId, string email, string[] roles, DateTime expires, SigningCredentials credentials)
    {
        var claims = new List<Claim>
        {
            new(ClaimsPrincipalExtensions.SubjectClaim, userId.ToString()),
            new(ClaimsPrincipalExtensions.EmailClaim, email),
        };
        claims.AddRange(roles.Select(r => new Claim(ClaimsPrincipalExtensions.RoleClaim, r)));
        return Handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = expires.AddMinutes(-20),
            IssuedAt = expires.AddMinutes(-20),
            Expires = expires,
            SigningCredentials = credentials,
        });
    }

    public void Dispose() => _rsa.Dispose();
}

public static class HttpClientTokenExtensions
{
    /// <summary>Sends this access token on every request of the client.</summary>
    public static HttpClient WithToken(this HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
