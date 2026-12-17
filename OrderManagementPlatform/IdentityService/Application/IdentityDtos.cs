using System.ComponentModel.DataAnnotations;

namespace IdentityService.Application;

public sealed record RegisterRequest(
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(128)] string Password);

public sealed record LoginRequest(
    [Required] string Email,
    [Required] string Password);

public sealed record RefreshRequest([Required] string RefreshToken);

/// <summary>What login and refresh return. <c>expiresIn</c> is the access token lifetime in seconds.</summary>
public sealed record TokenResponse(
    string AccessToken,
    string TokenType,
    int ExpiresIn,
    string RefreshToken,
    DateTime RefreshTokenExpiresAt);

public sealed record UserResponse(Guid Id, string Email, IReadOnlyList<string> Roles, DateTime CreatedAt);

public sealed record SetRolesRequest([Required] IReadOnlyList<string> Roles);

public sealed record UserQuery(int Page = 1, int PageSize = 20, string? Search = null)
{
    public const int MaxPageSize = 100;
}

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
