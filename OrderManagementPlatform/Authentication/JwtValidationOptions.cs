namespace Authentication;

/// <summary>
/// How a service checks IdentityService's access tokens (ADR-0013), bound from the <c>Jwt</c> section.
/// Set <see cref="Authority"/> to fetch the signing keys from IdentityService, or <see cref="PublicKeyPem"/> to give the key directly.
/// </summary>
public sealed class JwtValidationOptions
{
    public const string SectionName = "Jwt";

    /// <summary>Expected <c>iss</c> claim.</summary>
    public string Issuer { get; set; } = "";

    /// <summary>Expected <c>aud</c> claim.</summary>
    public string Audience { get; set; } = "";

    /// <summary>
    /// IdentityService base URL. Keys are read from its <c>/.well-known/openid-configuration</c> and cached;
    /// a token with an unknown key id makes the handler fetch them again.
    /// </summary>
    public string? Authority { get; set; }

    /// <summary>Allow an <c>http://</c> <see cref="Authority"/>. Development only.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>The RSA public key as PEM. Used instead of <see cref="Authority"/>, for example in tests.</summary>
    public string? PublicKeyPem { get; set; }
}
