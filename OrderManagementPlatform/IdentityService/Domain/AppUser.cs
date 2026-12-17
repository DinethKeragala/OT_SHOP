using Microsoft.AspNetCore.Identity;

namespace IdentityService.Domain;

/// <summary>A user account. The user name is always the email address.</summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public DateTime CreatedAt { get; set; }
}
