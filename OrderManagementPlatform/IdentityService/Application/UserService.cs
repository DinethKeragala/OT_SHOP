using IdentityService.Domain;
using IdentityService.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace IdentityService.Application;

/// <summary>Reading users and managing their roles.</summary>
public sealed class UserService(UserManager<AppUser> users, UserDbContext db, ILogger<UserService> logger)
{
    public async Task<UserResponse?> GetAsync(Guid id, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return null;
        return ToResponse(user, await RolesOfAsync([user.Id], ct));
    }

    /// <summary>Sorted by email. <c>search</c> matches part of the email, ignoring case.</summary>
    public async Task<PagedResponse<UserResponse>> ListAsync(UserQuery query, CancellationToken ct)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, UserQuery.MaxPageSize);

        var users = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToUpperInvariant();
            users = users.Where(u => u.NormalizedEmail!.Contains(search));
        }

        var total = await users.CountAsync(ct);
        var items = await users
            .OrderBy(u => u.NormalizedEmail)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        var roles = await RolesOfAsync(items.Select(u => u.Id).ToList(), ct);

        return new PagedResponse<UserResponse>(items.Select(u => ToResponse(u, roles)).ToList(), page, pageSize, total);
    }

    /// <summary>
    /// Replaces the user's roles. Takes effect at the user's next login or refresh: access tokens already issued
    /// keep their roles until they expire. An admin cannot remove Admin from their own account.
    /// </summary>
    public async Task<UserResponse?> SetRolesAsync(Guid id, SetRolesRequest request, Guid callerId, CancellationToken ct)
    {
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in request.Roles)
        {
            var role = Roles.All.FirstOrDefault(r => string.Equals(r, name?.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new RequestValidationException("roles", $"Unknown role '{name}'. Known roles: {string.Join(", ", Roles.All)}.");
            wanted.Add(role);
        }
        if (id == callerId && !wanted.Contains(Roles.Admin))
            throw new RequestValidationException("roles", "You cannot remove the Admin role from your own account.");

        var user = await users.FindByIdAsync(id.ToString());
        if (user is null) return null;

        var current = (await users.GetRolesAsync(user)).ToHashSet(StringComparer.Ordinal);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        Check(await users.RemoveFromRolesAsync(user, current.Except(wanted)));
        Check(await users.AddToRolesAsync(user, wanted.Except(current)));
        await tx.CommitAsync(ct);

        logger.LogInformation("User {CallerId} set roles of user {UserId} to {Roles}.", callerId, id, string.Join(",", wanted));
        return new UserResponse(user.Id, user.Email ?? "", wanted.Order(StringComparer.Ordinal).ToList(), user.CreatedAt);
    }

    private async Task<ILookup<Guid, string>> RolesOfAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        var pairs = await (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            where userIds.Contains(ur.UserId)
            select new { ur.UserId, r.Name }).ToListAsync(ct);
        return pairs.ToLookup(p => p.UserId, p => p.Name!);
    }

    private static UserResponse ToResponse(AppUser u, ILookup<Guid, string> roles) =>
        new(u.Id, u.Email ?? "", roles[u.Id].Order(StringComparer.Ordinal).ToList(), u.CreatedAt);

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}
