using IdentityService.Domain;
using IdentityService.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace IdentityService.Application;

/// <summary>Registration, login, token refresh and logout. Works on the DbContext directly (ADR-0002).</summary>
public sealed class AuthService(
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    UserDbContext db,
    TokenService tokens,
    IOptions<JwtOptions> options,
    TimeProvider clock,
    ILogger<AuthService> logger)
{
    private const string InvalidCredentials = "Invalid email or password.";
    private const string InvalidRefreshToken = "The refresh token is invalid or expired. Log in again.";

    /// <summary>Creates a user with the Customer role.</summary>
    public async Task<UserResponse> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var email = request.Email.Trim();
        var user = new AppUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            CreatedAt = Now(),
        };

        // User and role in one transaction: no account is left without a role.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var created = await users.CreateAsync(user, request.Password);
            if (!created.Succeeded) throw ToException(created);

            var role = await users.AddToRoleAsync(user, Roles.Customer);
            if (!role.Succeeded) throw new InvalidOperationException($"Could not add role {Roles.Customer}: {Describe(role)}");

            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two registrations with the same email at the same moment: the unique index decides.
            throw new ConflictException($"An account with email '{email}' already exists.");
        }

        logger.LogInformation("Registered user {UserId}.", user.Id);
        return new UserResponse(user.Id, email, [Roles.Customer], user.CreatedAt);
    }

    /// <summary>Checks the password (with lockout) and starts a new refresh token family.</summary>
    public async Task<TokenResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null) throw new AuthenticationFailedException(InvalidCredentials);

        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            // Same answer for a wrong password and a locked account, so the response does not confirm the account exists.
            if (result.IsLockedOut) logger.LogWarning("Login refused for locked-out user {UserId}.", user.Id);
            throw new AuthenticationFailedException(InvalidCredentials);
        }

        var (refreshToken, hash) = TokenService.CreateRefreshToken();
        var stored = RefreshToken.Issue(user.Id, familyId: Guid.CreateVersion7(), hash, Now(), options.Value.RefreshTokenLifetime);
        db.RefreshTokens.Add(stored);
        await db.SaveChangesAsync(ct);

        return await CreateResponseAsync(user, refreshToken, stored);
    }

    /// <summary>
    /// Exchanges a refresh token for new tokens and rotates it. A token that was already used means a replay:
    /// every token of its family is revoked, so whoever holds them must log in again.
    /// </summary>
    public async Task<TokenResponse> RefreshAsync(RefreshRequest request, CancellationToken ct)
    {
        var now = Now();
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == TokenService.Hash(request.RefreshToken), ct);
        if (stored is null) throw new AuthenticationFailedException(InvalidRefreshToken);

        switch (stored.CheckUsable(now))
        {
            case RefreshTokenState.Expired:
                throw new AuthenticationFailedException(InvalidRefreshToken);
            case RefreshTokenState.Reused:
                logger.LogWarning("Refresh token {TokenId} was used again after rotation; revoking family {FamilyId}.", stored.Id, stored.FamilyId);
                await RevokeFamilyAsync(stored.FamilyId, now, ct);
                throw new AuthenticationFailedException(InvalidRefreshToken);
        }

        var user = await users.FindByIdAsync(stored.UserId.ToString());
        if (user is null || await users.IsLockedOutAsync(user))
        {
            await RevokeFamilyAsync(stored.FamilyId, now, ct);
            throw new AuthenticationFailedException(InvalidRefreshToken);
        }

        var (refreshToken, hash) = TokenService.CreateRefreshToken();
        var next = stored.Rotate(hash, now, options.Value.RefreshTokenLifetime);
        db.RefreshTokens.Add(next);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request used the same token at the same moment: also a replay.
            logger.LogWarning("Refresh token {TokenId} was used by two requests at once; revoking family {FamilyId}.", stored.Id, stored.FamilyId);
            db.ChangeTracker.Clear();
            await RevokeFamilyAsync(stored.FamilyId, now, ct);
            throw new AuthenticationFailedException(InvalidRefreshToken);
        }

        return await CreateResponseAsync(user, refreshToken, next);
    }

    /// <summary>Revokes the refresh token's whole family. Unknown or already revoked tokens are ignored.</summary>
    public async Task LogoutAsync(RefreshRequest request, CancellationToken ct)
    {
        var familyId = await db.RefreshTokens
            .Where(t => t.TokenHash == TokenService.Hash(request.RefreshToken))
            .Select(t => (Guid?)t.FamilyId)
            .SingleOrDefaultAsync(ct);
        if (familyId is { } id) await RevokeFamilyAsync(id, Now(), ct);
    }

    private async Task<TokenResponse> CreateResponseAsync(AppUser user, string refreshToken, RefreshToken stored)
    {
        var roles = await users.GetRolesAsync(user);
        var access = tokens.CreateAccessToken(user, roles);
        return new TokenResponse(
            access.Value,
            TokenType: "Bearer",
            ExpiresIn: (int)options.Value.AccessTokenLifetime.TotalSeconds,
            refreshToken,
            stored.ExpiresAt);
    }

    private Task RevokeFamilyAsync(Guid familyId, DateTime now, CancellationToken ct) =>
        db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static Exception ToException(IdentityResult result)
    {
        if (result.Errors.Any(e => e.Code is "DuplicateUserName" or "DuplicateEmail"))
            return new ConflictException("An account with this email already exists.");

        var errors = result.Errors
            .GroupBy(e => e.Code.StartsWith("Password", StringComparison.Ordinal) ? "password"
                : e.Code is "InvalidEmail" or "InvalidUserName" ? "email"
                : "")
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray());
        return new RequestValidationException(errors);
    }

    private static string Describe(IdentityResult result) => string.Join(" ", result.Errors.Select(e => e.Description));
}
