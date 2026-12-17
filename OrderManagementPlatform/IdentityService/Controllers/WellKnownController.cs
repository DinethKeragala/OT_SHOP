using IdentityService.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace IdentityService.Controllers;

/// <summary>
/// Public keys for other services to check token signatures (ADR-0013). The discovery document lets
/// ASP.NET Core's JwtBearer handler find the keys by itself (set its Authority to this service's URL).
/// </summary>
[ApiController]
[Route(".well-known")]
[Produces("application/json")]
public sealed class WellKnownController(SigningKey key, IOptions<JwtOptions> options) : ControllerBase
{
    [HttpGet("jwks.json")]
    [ResponseCache(Duration = 300)]
    public IActionResult Jwks() => Ok(new { keys = new[] { key.ToPublicJwk() } });

    [HttpGet("openid-configuration")]
    [ResponseCache(Duration = 300)]
    public IActionResult Discovery() => Ok(new
    {
        issuer = options.Value.Issuer,
        jwks_uri = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/.well-known/jwks.json",
        id_token_signing_alg_values_supported = new[] { "RS256" },
    });
}
