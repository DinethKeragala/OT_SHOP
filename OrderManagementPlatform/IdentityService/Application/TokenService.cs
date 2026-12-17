using System.Security.Claims;
using System.Security.Cryptography;
using IdentityService.Domain;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace IdentityService.Application;

public sealed record IssuedToken(string Value, DateTime ExpiresAt);

/// <summary>Creates signed access tokens and random refresh tokens.</summary>
public sealed class TokenService(SigningKey key, IOptions<JwtOptions> options, TimeProvider clock)
{
    /// <summary>Claim names in the token. Other services read these (no claim type mapping).</summary>
    public static class ClaimNames
    {
        public const string Subject = JwtRegisteredClaimNames.Sub;
        public const string Email = JwtRegisteredClaimNames.Email;
        public const string Role = "role";
    }

    private static readonly JsonWebTokenHandler Handler = new();

    public IssuedToken CreateAccessToken(AppUser user, IEnumerable<string> roles)
    {
        var o = options.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now + o.AccessTokenLifetime;

        var claims = new List<Claim>
        {
            new(ClaimNames.Subject, user.Id.ToString()),
            new(ClaimNames.Email, user.Email ?? ""),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };
        claims.AddRange(roles.Order(StringComparer.Ordinal).Select(r => new Claim(ClaimNames.Role, r)));

        var token = Handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = key.Credentials,
        });
        return new IssuedToken(token, expires);
    }

    /// <summary>A new refresh token (256 random bits, base64url) and the hash to store for it.</summary>
    public static (string Token, string Hash) CreateRefreshToken()
    {
        var token = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        return (token, Hash(token));
    }

    /// <summary>SHA-256, hex. The token is random enough that a salt adds nothing.</summary>
    public static string Hash(string refreshToken) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(refreshToken)));
}
