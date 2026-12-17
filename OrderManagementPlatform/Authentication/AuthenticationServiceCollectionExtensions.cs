using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Authentication;

public static class AuthenticationServiceCollectionExtensions
{
    /// <summary>
    /// Checks IdentityService's access tokens on every request (ADR-0013): RS256 signature, issuer, audience and lifetime.
    /// Every endpoint then needs a signed-in user unless it is marked <c>[AllowAnonymous]</c> or <c>.AllowAnonymous()</c>.
    /// Roles are checked with <c>[Authorize(Roles = Roles.Admin)]</c>.
    /// </summary>
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(JwtValidationOptions.SectionName).Get<JwtValidationOptions>() ?? new();
        if (string.IsNullOrWhiteSpace(options.Issuer) || string.IsNullOrWhiteSpace(options.Audience))
            throw new InvalidOperationException("Jwt:Issuer and Jwt:Audience must be configured.");
        if (string.IsNullOrWhiteSpace(options.Authority) == string.IsNullOrWhiteSpace(options.PublicKeyPem))
            throw new InvalidOperationException("Configure exactly one of Jwt:Authority (IdentityService URL) and Jwt:PublicKeyPem.");

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(jwt =>
        {
            jwt.MapInboundClaims = false; // keep "sub", "email", "role" as IdentityService wrote them
            jwt.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = options.Issuer,
                ValidAudience = options.Audience,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                NameClaimType = ClaimsPrincipalExtensions.EmailClaim,
                RoleClaimType = ClaimsPrincipalExtensions.RoleClaim,
                ClockSkew = TimeSpan.FromSeconds(30),
            };

            if (!string.IsNullOrWhiteSpace(options.PublicKeyPem))
            {
                var rsa = RSA.Create(); // lives as long as the app
                rsa.ImportFromPem(options.PublicKeyPem);
                jwt.TokenValidationParameters.IssuerSigningKey = new RsaSecurityKey(rsa);
            }
            else
            {
                jwt.Authority = options.Authority;
                jwt.RequireHttpsMetadata = options.RequireHttpsMetadata;
            }
        });

        // Secure by default: an endpoint someone forgot to annotate is not left open.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        return services;
    }
}
