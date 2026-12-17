using IdentityService.Domain;

namespace IdentityService.UnitTests;

public class RefreshTokenTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    private static RefreshToken NewToken() => RefreshToken.Issue(Guid.NewGuid(), Guid.NewGuid(), "hash-1", Now, Lifetime);

    [Fact]
    public void A_new_token_is_usable_until_it_expires()
    {
        var token = NewToken();

        Assert.Equal(RefreshTokenState.Usable, token.CheckUsable(Now));
        Assert.Equal(RefreshTokenState.Usable, token.CheckUsable(Now + Lifetime - TimeSpan.FromSeconds(1)));
        Assert.Equal(RefreshTokenState.Expired, token.CheckUsable(Now + Lifetime));
    }

    [Fact]
    public void Rotating_revokes_the_token_and_returns_its_successor_in_the_same_family()
    {
        var token = NewToken();
        var later = Now.AddHours(1);

        var next = token.Rotate("hash-2", later, Lifetime);

        Assert.Equal(later, token.RevokedAt);
        Assert.Equal(next.Id, token.ReplacedById);
        Assert.Equal(token.FamilyId, next.FamilyId);
        Assert.Equal(token.UserId, next.UserId);
        Assert.Equal("hash-2", next.TokenHash);
        Assert.Equal(later + Lifetime, next.ExpiresAt);
        Assert.Equal(RefreshTokenState.Usable, next.CheckUsable(later));
    }

    [Fact]
    public void A_rotated_token_presented_again_is_a_replay()
    {
        var token = NewToken();
        token.Rotate("hash-2", Now, Lifetime);

        Assert.Equal(RefreshTokenState.Reused, token.CheckUsable(Now));
        Assert.Throws<InvalidOperationException>(() => token.Rotate("hash-3", Now, Lifetime));
    }

    [Fact]
    public void Replay_is_reported_even_after_expiry()
    {
        var token = NewToken();
        token.Revoke(Now);

        Assert.Equal(RefreshTokenState.Reused, token.CheckUsable(Now + Lifetime + TimeSpan.FromDays(1)));
    }

    [Fact]
    public void An_expired_token_cannot_be_rotated()
    {
        var token = NewToken();

        Assert.Throws<InvalidOperationException>(() => token.Rotate("hash-2", Now + Lifetime, Lifetime));
    }

    [Fact]
    public void Revoking_twice_keeps_the_first_time()
    {
        var token = NewToken();
        token.Revoke(Now);
        token.Revoke(Now.AddHours(1));

        Assert.Equal(Now, token.RevokedAt);
    }
}
