namespace IdentityService.Domain;

/// <summary>
/// A long-lived token that is exchanged for a new access token. Only its SHA-256 hash is stored.
/// Each use rotates it: the old token is revoked and replaced by a new one in the same family.
/// Presenting a revoked token again means it was stolen or replayed, so the whole family is revoked.
/// </summary>
public sealed class RefreshToken
{
    private RefreshToken() { } // EF Core

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }

    /// <summary>All tokens descended from one login share a family id.</summary>
    public Guid FamilyId { get; private set; }

    public string TokenHash { get; private set; } = "";
    public DateTime CreatedAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }

    /// <summary>The token that replaced this one when it was used. Null if it was revoked without being used.</summary>
    public Guid? ReplacedById { get; private set; }

    /// <summary>Optimistic concurrency (PostgreSQL xmin): two requests using the same token cannot both win.</summary>
    public uint Version { get; private set; }

    public static RefreshToken Issue(Guid userId, Guid familyId, string tokenHash, DateTime now, TimeSpan lifetime)
    {
        if (lifetime <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(lifetime));
        return new RefreshToken
        {
            Id = Guid.CreateVersion7(now),
            UserId = userId,
            FamilyId = familyId,
            TokenHash = tokenHash,
            CreatedAt = now,
            ExpiresAt = now + lifetime,
        };
    }

    public bool IsRevoked => RevokedAt is not null;
    public bool IsExpired(DateTime now) => now >= ExpiresAt;

    /// <summary>
    /// Uses this token: revokes it and returns its successor in the same family.
    /// Call only when <see cref="CheckUsable"/> returned <see cref="RefreshTokenState.Usable"/>.
    /// </summary>
    public RefreshToken Rotate(string newTokenHash, DateTime now, TimeSpan lifetime)
    {
        if (CheckUsable(now) != RefreshTokenState.Usable)
            throw new InvalidOperationException("Only a usable refresh token can be rotated.");

        var next = Issue(UserId, FamilyId, newTokenHash, now, lifetime);
        RevokedAt = now;
        ReplacedById = next.Id;
        return next;
    }

    /// <summary>Revokes the token. Repeat calls keep the first revocation time.</summary>
    public void Revoke(DateTime now) => RevokedAt ??= now;

    public RefreshTokenState CheckUsable(DateTime now) =>
        IsRevoked ? RefreshTokenState.Reused
        : IsExpired(now) ? RefreshTokenState.Expired
        : RefreshTokenState.Usable;
}

public enum RefreshTokenState
{
    Usable,
    Expired,

    /// <summary>Already revoked: a replay. The caller must revoke the whole family.</summary>
    Reused,
}
