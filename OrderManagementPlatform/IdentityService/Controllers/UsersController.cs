using IdentityService.Application;
using IdentityService.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IdentityService.Controllers;

[ApiController]
[Route("api/users")]
[Authorize]
[Produces("application/json")]
public sealed class UsersController(UserService users) : ControllerBase
{
    [HttpGet("me")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Me(CancellationToken ct) =>
        await users.GetAsync(CallerId, ct) is { } user ? Ok(user) : Unauthorized(); // token for a deleted user

    [HttpGet("{id:guid}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        await users.GetAsync(id, ct) is { } user ? Ok(user) : NotFound();

    /// <summary>Sorted by email. Optional <c>search</c> matches part of the email.</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<PagedResponse<UserResponse>>(StatusCodes.Status200OK)]
    public Task<PagedResponse<UserResponse>> List([FromQuery] UserQuery query, CancellationToken ct) =>
        users.ListAsync(query, ct);

    /// <summary>Replaces the user's roles. The user gets them in tokens issued from the next login or refresh.</summary>
    [HttpPut("{id:guid}/roles")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetRoles(Guid id, SetRolesRequest request, CancellationToken ct) =>
        await users.SetRolesAsync(id, request, CallerId, ct) is { } user ? Ok(user) : NotFound();

    private Guid CallerId => Guid.Parse(User.FindFirst(TokenService.ClaimNames.Subject)!.Value);
}
