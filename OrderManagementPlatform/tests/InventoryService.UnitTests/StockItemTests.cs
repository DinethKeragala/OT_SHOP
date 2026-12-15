using InventoryService.Domain;

namespace InventoryService.UnitTests;

public class StockItemTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T1 = T0.AddHours(1);

    [Fact]
    public void Create_sets_fields()
    {
        var productId = Guid.NewGuid();

        var item = StockItem.Create(productId, 10, T0);

        Assert.Equal(productId, item.ProductId);
        Assert.Equal(10, item.OnHand);
        Assert.Equal(0, item.Reserved);
        Assert.Equal(10, item.Available);
        Assert.Equal(T0, item.CreatedAt);
        Assert.Equal(T0, item.UpdatedAt);
    }

    [Fact]
    public void Create_allows_zero_quantity() =>
        Assert.Equal(0, StockItem.Create(Guid.NewGuid(), 0, T0).OnHand);

    [Fact]
    public void Create_rejects_empty_product_id() =>
        Assert.Throws<DomainException>(() => StockItem.Create(Guid.Empty, 1, T0));

    [Fact]
    public void Create_rejects_negative_quantity() =>
        Assert.Throws<DomainException>(() => StockItem.Create(Guid.NewGuid(), -1, T0));

    [Theory]
    [InlineData(5, 15)]
    [InlineData(-4, 6)]
    [InlineData(-10, 0)]
    public void Adjust_changes_on_hand(int delta, int expected)
    {
        var item = StockItem.Create(Guid.NewGuid(), 10, T0);

        item.Adjust(delta, T1);

        Assert.Equal(expected, item.OnHand);
        Assert.Equal(T1, item.UpdatedAt);
    }

    [Fact]
    public void Adjust_rejects_zero() =>
        Assert.Throws<DomainException>(() => StockItem.Create(Guid.NewGuid(), 10, T0).Adjust(0, T1));

    [Fact]
    public void Adjust_cannot_remove_reserved_units()
    {
        var (item, _) = ItemWithReservation(onHand: 10, reserved: 7);

        Assert.Throws<DomainException>(() => item.Adjust(-4, T1));
        Assert.Equal(10, item.OnHand);

        item.Adjust(-3, T1); // exactly the available units
        Assert.Equal(7, item.OnHand);
        Assert.Equal(0, item.Available);
    }

    [Fact]
    public void Adjust_rejects_overflow()
    {
        var item = StockItem.Create(Guid.NewGuid(), int.MaxValue - 1, T0);
        Assert.Throws<DomainException>(() => item.Adjust(2, T1));
    }

    /// <summary>Stock items are only reserved through a reservation, so tests build one that way.</summary>
    internal static (StockItem Item, Reservation Reservation) ItemWithReservation(int onHand, int reserved)
    {
        var item = StockItem.Create(Guid.NewGuid(), onHand, T0);
        var lines = Reservation.NormalizeLines([(item.ProductId, reserved)]);
        var outcome = Reservation.Place(Guid.NewGuid(), lines, new Dictionary<Guid, StockItem> { [item.ProductId] = item },
            T0, TimeSpan.FromMinutes(15));
        return (item, outcome.Reservation);
    }
}
