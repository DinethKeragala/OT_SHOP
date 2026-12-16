using InventoryService.Domain;

namespace InventoryService.UnitTests;

public class ReservationTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T1 = T0.AddMinutes(5);
    private static readonly TimeSpan Hold = TimeSpan.FromMinutes(15);

    private static Dictionary<Guid, StockItem> Stock(params int[] onHand) =>
        onHand.Select(q => StockItem.Create(Guid.NewGuid(), q, T0)).ToDictionary(s => s.ProductId);

    private static ReservationOutcome Place(Dictionary<Guid, StockItem> stock, params (Guid, int)[] lines) =>
        Reservation.Place(Guid.NewGuid(), Reservation.NormalizeLines(lines), stock, T0, Hold);

    [Fact]
    public void NormalizeLines_merges_duplicates_and_sorts_by_product()
    {
        Guid a = Guid.Parse("00000000-0000-0000-0000-000000000002"), b = Guid.Parse("00000000-0000-0000-0000-000000000001");

        var lines = Reservation.NormalizeLines([(a, 2), (b, 1), (a, 3)]);

        Assert.Equal([(b, 1), (a, 5)], lines.Select(l => (l.ProductId, l.Quantity)));
    }

    [Fact]
    public void NormalizeLines_rejects_empty_list() =>
        Assert.Throws<DomainException>(() => Reservation.NormalizeLines([]));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NormalizeLines_rejects_non_positive_quantity(int quantity) =>
        Assert.Throws<DomainException>(() => Reservation.NormalizeLines([(Guid.NewGuid(), quantity)]));

    [Fact]
    public void NormalizeLines_rejects_empty_product_id() =>
        Assert.Throws<DomainException>(() => Reservation.NormalizeLines([(Guid.Empty, 1)]));

    [Fact]
    public void NormalizeLines_rejects_quantity_overflow_after_merge()
    {
        var id = Guid.NewGuid();
        Assert.Throws<DomainException>(() => Reservation.NormalizeLines([(id, int.MaxValue), (id, 1)]));
    }

    [Fact]
    public void Place_with_enough_stock_holds_every_line()
    {
        var stock = Stock(10, 3);
        var (a, b) = (stock.Keys.First(), stock.Keys.Last());

        var outcome = Place(stock, (a, 4), (b, 3));

        Assert.Empty(outcome.Shortfalls);
        Assert.Equal(ReservationStatus.Pending, outcome.Reservation.Status);
        Assert.Equal(T0 + Hold, outcome.Reservation.ExpiresAt);
        Assert.Equal(4, stock[a].Reserved);
        Assert.Equal(6, stock[a].Available);
        Assert.Equal(3, stock[b].Reserved);
        Assert.Equal(0, stock[b].Available);
    }

    [Fact]
    public void Place_with_one_short_line_holds_nothing()
    {
        var stock = Stock(10, 3);
        var (a, b) = (stock.Keys.First(), stock.Keys.Last());

        var outcome = Place(stock, (a, 4), (b, 5));

        Assert.Equal(ReservationStatus.Rejected, outcome.Reservation.Status);
        Assert.Null(outcome.Reservation.ExpiresAt);
        Assert.Equal([new StockShortfall(b, 5, 3)], outcome.Shortfalls);
        Assert.All(stock.Values, s => Assert.Equal(0, s.Reserved));
    }

    [Fact]
    public void Place_with_unknown_product_is_rejected_with_zero_available()
    {
        var unknown = Guid.NewGuid();

        var outcome = Place(Stock(), (unknown, 1));

        Assert.Equal(ReservationStatus.Rejected, outcome.Reservation.Status);
        Assert.Equal([new StockShortfall(unknown, 1, 0)], outcome.Shortfalls);
    }

    [Fact]
    public void Place_rejects_empty_order_id() =>
        Assert.Throws<DomainException>(() =>
            Reservation.Place(Guid.Empty, Reservation.NormalizeLines([(Guid.NewGuid(), 1)]), Stock(), T0, Hold));

    [Fact]
    public void Commit_removes_held_units_from_stock()
    {
        var stock = Stock(10);
        var id = stock.Keys.Single();
        var reservation = Place(stock, (id, 4)).Reservation;

        reservation.Commit(stock, T1);

        Assert.Equal(ReservationStatus.Committed, reservation.Status);
        Assert.Null(reservation.ExpiresAt);
        Assert.Equal(T1, reservation.UpdatedAt);
        Assert.Equal(6, stock[id].OnHand);
        Assert.Equal(0, stock[id].Reserved);
        Assert.Equal(6, stock[id].Available);
    }

    [Fact]
    public void Release_returns_held_units_to_available()
    {
        var stock = Stock(10);
        var id = stock.Keys.Single();
        var reservation = Place(stock, (id, 4)).Reservation;

        reservation.Release(stock, T1);

        Assert.Equal(ReservationStatus.Released, reservation.Status);
        Assert.Equal(10, stock[id].OnHand);
        Assert.Equal(0, stock[id].Reserved);
    }

    [Fact]
    public void Commit_and_release_are_idempotent()
    {
        var stock = Stock(10, 10);
        var (a, b) = (stock.Keys.First(), stock.Keys.Last());
        var committed = Place(stock, (a, 4)).Reservation;
        var released = Place(stock, (b, 4)).Reservation;

        committed.Commit(stock, T1);
        committed.Commit(stock, T1.AddMinutes(1));
        released.Release(stock, T1);
        released.Release(stock, T1.AddMinutes(1));

        Assert.Equal(6, stock[a].OnHand);
        Assert.Equal(T1, committed.UpdatedAt);
        Assert.Equal(10, stock[b].OnHand);
        Assert.Equal(0, stock[b].Reserved);
        Assert.Equal(T1, released.UpdatedAt);
    }

    [Fact]
    public void Committed_reservation_cannot_be_released()
    {
        var stock = Stock(10);
        var reservation = Place(stock, (stock.Keys.Single(), 4)).Reservation;
        reservation.Commit(stock, T1);

        Assert.Throws<ReservationStateException>(() => reservation.Release(stock, T1));
    }

    [Fact]
    public void Released_reservation_cannot_be_committed()
    {
        var stock = Stock(10);
        var reservation = Place(stock, (stock.Keys.Single(), 4)).Reservation;
        reservation.Release(stock, T1);

        Assert.Throws<ReservationStateException>(() => reservation.Commit(stock, T1));
    }

    [Fact]
    public void Rejected_reservation_cannot_be_committed_but_release_is_a_no_op()
    {
        var stock = Stock(1);
        var reservation = Place(stock, (stock.Keys.Single(), 5)).Reservation;

        Assert.Throws<ReservationStateException>(() => reservation.Commit(stock, T1));

        reservation.Release(stock, T1);
        Assert.Equal(ReservationStatus.Rejected, reservation.Status);
    }

    [Fact]
    public void Expire_releases_a_due_pending_reservation()
    {
        var stock = Stock(10);
        var id = stock.Keys.Single();
        var reservation = Place(stock, (id, 4)).Reservation;

        Assert.False(reservation.Expire(stock, T0 + Hold - TimeSpan.FromSeconds(1)));
        Assert.Equal(4, stock[id].Reserved);

        Assert.True(reservation.Expire(stock, T0 + Hold));
        Assert.Equal(ReservationStatus.Expired, reservation.Status);
        Assert.Null(reservation.ExpiresAt);
        Assert.Equal(0, stock[id].Reserved);
        Assert.Equal(10, stock[id].OnHand);
    }

    [Fact]
    public void Expire_does_nothing_to_finished_reservations()
    {
        var stock = Stock(10);
        var reservation = Place(stock, (stock.Keys.Single(), 4)).Reservation;
        reservation.Commit(stock, T1);

        Assert.False(reservation.Expire(stock, T0 + Hold * 2));
        Assert.Equal(ReservationStatus.Committed, reservation.Status);
    }

    [Fact]
    public void Expired_reservation_cannot_be_committed_but_release_is_a_no_op()
    {
        var stock = Stock(10);
        var reservation = Place(stock, (stock.Keys.Single(), 4)).Reservation;
        reservation.Expire(stock, T0 + Hold);

        Assert.Throws<ReservationStateException>(() => reservation.Commit(stock, T1));
        reservation.Release(stock, T1);
        Assert.Equal(ReservationStatus.Expired, reservation.Status);
    }

    [Fact]
    public void HasSameLines_compares_products_and_quantities()
    {
        var stock = Stock(10, 10);
        var (a, b) = (stock.Keys.First(), stock.Keys.Last());
        var reservation = Place(stock, (a, 1), (b, 2)).Reservation;

        Assert.True(reservation.HasSameLines(Reservation.NormalizeLines([(b, 2), (a, 1)])));
        Assert.False(reservation.HasSameLines(Reservation.NormalizeLines([(a, 1), (b, 3)])));
        Assert.False(reservation.HasSameLines(Reservation.NormalizeLines([(a, 1)])));
    }
}
