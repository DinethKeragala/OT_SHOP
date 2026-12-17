using System.Security.Claims;

namespace Authentication;

/// <summary>Reads the caller from a validated access token. Claim names are those IdentityService writes (no claim type mapping).</summary>
public static class ClaimsPrincipalExtensions
{
    public const string SubjectClaim = "sub";
    public const string EmailClaim = "email";
    public const string RoleClaim = "role";

    /// <summary>The user id (<c>sub</c>). Throws if the token has none, which a valid token always has.</summary>
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(SubjectClaim), out var id)
            ? id
            : throw new InvalidOperationException("The access token has no valid 'sub' claim.");

    public static string? GetEmail(this ClaimsPrincipal user) => user.FindFirstValue(EmailClaim);

    public static bool IsAdmin(this ClaimsPrincipal user) => user.IsInRole(Roles.Admin);
}
