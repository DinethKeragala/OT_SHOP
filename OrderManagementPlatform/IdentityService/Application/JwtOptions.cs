namespace IdentityService.Application;

/// <summary>Token settings, bound from the <c>Jwt</c> section (ADR-0013).</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>The <c>iss</c> claim. Other services accept only tokens with this issuer.</summary>
    public string Issuer { get; set; } = "";

    /// <summary>The <c>aud</c> claim. Other services accept only tokens for this audience.</summary>
    public string Audience { get; set; } = "";

    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(14);

    /// <summary>RSA private key as PEM text. Takes precedence over <see cref="PrivateKeyPath"/>.</summary>
    public string? PrivateKeyPem { get; set; }

    /// <summary>
    /// Path of a PEM file with the RSA private key, relative to the content root.
    /// In Development the file is created on first start if it does not exist.
    /// </summary>
    public string? PrivateKeyPath { get; set; }
}
