namespace InventoryService.Domain;

/// <summary>
/// Stock level of one product. InventoryService owns this data; the product itself (name, price) is owned by ProductService.
/// Invariant: 0 &lt;= Reserved &lt;= OnHand.
/// </summary>
public sealed class StockItem
{
    public Guid ProductId { get; private set; }

    /// <summary>Units physically in stock, including the reserved ones.</summary>
    public int OnHand { get; private set; }

    /// <summary>Units held for pending reservations.</summary>
    public int Reserved { get; private set; }

    /// <summary>Units that can still be reserved.</summary>
    public int Available => OnHand - Reserved;

    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    /// <summary>Optimistic concurrency token, mapped to PostgreSQL's xmin system column.</summary>
    public uint Version { get; private set; }

    private StockItem() { } // EF Core

    public static StockItem Create(Guid productId, int onHand, DateTime utcNow)
    {
        if (productId == Guid.Empty)
            throw new DomainException("Product id is required.");
        if (onHand < 0)
            throw new DomainException("Quantity cannot be negative.");

        return new StockItem
        {
            ProductId = productId,
            OnHand = onHand,
            Reserved = 0,
            CreatedAt = utcNow,
            UpdatedAt = utcNow,
        };
    }

    /// <summary>Restock (positive delta) or correction (negative delta). Cannot remove units that are reserved.</summary>
    public void Adjust(int delta, DateTime utcNow)
    {
        if (delta == 0)
            throw new DomainException("Adjustment must not be zero.");

        var newOnHand = (long)OnHand + delta;
        if (newOnHand > int.MaxValue)
            throw new DomainException("Quantity is too large.");
        if (newOnHand < Reserved)
            throw new DomainException(
                $"Cannot remove {-delta} units: {OnHand} on hand, {Reserved} reserved, {Available} available.");

        OnHand = (int)newOnHand;
        UpdatedAt = utcNow;
    }

    internal void Reserve(int quantity, DateTime utcNow)
    {
        if (quantity <= 0)
            throw new DomainException("Quantity must be greater than zero.");
        if (quantity > Available)
            throw new DomainException($"Only {Available} units of product {ProductId} are available.");

        Reserved += quantity;
        UpdatedAt = utcNow;
    }

    /// <summary>Gives reserved units back to available stock (order cancelled).</summary>
    internal void ReleaseReserved(int quantity, DateTime utcNow)
    {
        EnsureReserved(quantity);
        Reserved -= quantity;
        UpdatedAt = utcNow;
    }

    /// <summary>Turns reserved units into a real deduction (order confirmed): they leave stock.</summary>
    internal void CommitReserved(int quantity, DateTime utcNow)
    {
        EnsureReserved(quantity);
        Reserved -= quantity;
        OnHand -= quantity;
        UpdatedAt = utcNow;
    }

    private void EnsureReserved(int quantity)
    {
        if (quantity <= 0 || quantity > Reserved)
            throw new DomainException($"Product {ProductId} has only {Reserved} reserved units, cannot take {quantity}.");
    }
}
