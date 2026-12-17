using System.Security.Cryptography;
using IdentityService.Application;

namespace IdentityService.UnitTests;

public class SigningKeyTests
{
    [Fact]
    public void A_key_exported_to_PEM_loads_back_with_the_same_key_id()
    {
        using var key = SigningKey.Generate();
        using var loaded = SigningKey.FromPem(key.ExportPrivateKeyPem());

        Assert.Equal(key.KeyId, loaded.KeyId);
    }

    [Fact]
    public void Different_keys_have_different_key_ids()
    {
        using var a = SigningKey.Generate();
        using var b = SigningKey.Generate();

        Assert.NotEqual(a.KeyId, b.KeyId);
    }

    [Fact]
    public void Keys_shorter_than_2048_bits_are_refused()
    {
        using var rsa = RSA.Create(1024);
        var pem = rsa.ExportPkcs8PrivateKeyPem();

        Assert.Throws<InvalidOperationException>(() => SigningKey.FromPem(pem));
    }

    [Fact]
    public void Public_JWK_has_no_private_parts()
    {
        using var key = SigningKey.Generate();
        var json = System.Text.Json.JsonSerializer.Serialize(key.ToPublicJwk());

        Assert.Contains($"\"kid\":\"{key.KeyId}\"", json);
        Assert.Contains("\"kty\":\"RSA\"", json);
        Assert.Contains("\"alg\":\"RS256\"", json);
        Assert.DoesNotContain("\"d\":", json);
        Assert.DoesNotContain("\"p\":", json);
    }
}
