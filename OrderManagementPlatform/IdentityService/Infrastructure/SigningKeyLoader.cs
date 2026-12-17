using IdentityService.Application;

namespace IdentityService.Infrastructure;

/// <summary>Loads the token signing key from configuration (ADR-0013).</summary>
internal static class SigningKeyLoader
{
    public static SigningKey Load(JwtOptions options, IHostEnvironment env, ILogger logger)
    {
        if (!string.IsNullOrWhiteSpace(options.PrivateKeyPem))
            return SigningKey.FromPem(options.PrivateKeyPem);

        if (!string.IsNullOrWhiteSpace(options.PrivateKeyPath))
        {
            var path = Path.GetFullPath(options.PrivateKeyPath, env.ContentRootPath);
            if (File.Exists(path))
                return SigningKey.FromPem(File.ReadAllText(path));

            if (env.IsDevelopment())
            {
                // Development convenience: a key per machine, created once. The keys/ folder is git-ignored.
                var key = SigningKey.Generate();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, key.ExportPrivateKeyPem());
                logger.LogWarning("Created a development signing key at {Path}.", path);
                return key;
            }

            throw new InvalidOperationException($"Signing key file '{path}' (Jwt:PrivateKeyPath) does not exist.");
        }

        throw new InvalidOperationException("No token signing key: set Jwt:PrivateKeyPem or Jwt:PrivateKeyPath.");
    }
}
