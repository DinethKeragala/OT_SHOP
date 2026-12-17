using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace IdentityService.Application;

/// <summary>
/// The RSA key that signs access tokens (RS256). Only IdentityService holds the private part;
/// other services get the public part from <c>/.well-known/jwks.json</c> (ADR-0013).
/// </summary>
public sealed class SigningKey : IDisposable
{
    public const int MinimumKeySize = 2048;

    private readonly RSA _rsa;

    private SigningKey(RSA rsa)
    {
        if (rsa.KeySize < MinimumKeySize)
            throw new InvalidOperationException($"The signing key must be at least {MinimumKeySize} bits; it is {rsa.KeySize}.");

        _rsa = rsa;
        PublicKey = new RsaSecurityKey(rsa.ExportParameters(includePrivateParameters: false));
        KeyId = Base64UrlEncoder.Encode(PublicKey.ComputeJwkThumbprint());
        PublicKey.KeyId = KeyId;
        PrivateKey = new RsaSecurityKey(rsa) { KeyId = KeyId };
        Credentials = new SigningCredentials(PrivateKey, SecurityAlgorithms.RsaSha256);
    }

    /// <summary>The <c>kid</c> header: the RFC 7638 thumbprint of the public key, so it changes when the key does.</summary>
    public string KeyId { get; }

    public RsaSecurityKey PublicKey { get; }
    public RsaSecurityKey PrivateKey { get; }
    public SigningCredentials Credentials { get; }

    public static SigningKey FromPem(string pem)
    {
        var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(pem);
            return new SigningKey(rsa);
        }
        catch
        {
            rsa.Dispose();
            throw;
        }
    }

    public static SigningKey Generate() => new(RSA.Create(MinimumKeySize));

    public string ExportPrivateKeyPem() => _rsa.ExportPkcs8PrivateKeyPem();

    /// <summary>The public key as a JSON Web Key (RFC 7517).</summary>
    public object ToPublicJwk()
    {
        var p = PublicKey.Parameters;
        return new
        {
            kty = "RSA",
            use = "sig",
            alg = SecurityAlgorithms.RsaSha256,
            kid = KeyId,
            n = Base64UrlEncoder.Encode(p.Modulus),
            e = Base64UrlEncoder.Encode(p.Exponent),
        };
    }

    public void Dispose() => _rsa.Dispose();
}
