namespace InventoryService.Domain;

public enum ReservationStatus
{
    /// <summary>Stock is held for the order.</summary>
    Pending,

    /// <summary>The order was confirmed; the units left stock.</summary>
    Committed,

    /// <summary>The order was cancelled; the units went back to available stock.</summary>
    Released,

    /// <summary>Not enough stock when the order was placed; nothing was held.</summary>
    Rejected,

    /// <summary>Still pending at its expiry time; the expiry job gave the units back to available stock.</summary>
    Expired,
}

/// <summary>One product line of a reservation.</summary>
public sealed class ReservationLine
{
    public Guid ProductId { get; private set; }
    public int Quantity { get; private set; }

    private ReservationLine() { } // EF Core

    internal ReservationLine(Guid productId, int quantity)
    {
        ProductId = productId;
        Quantity = quantity;
    }
}

/// <summary>A product line that could not be reserved.</summary>
public sealed record StockShortfall(Guid ProductId, int Requested, int Available);

/// <summary>Result of placing a reservation. Shortfalls is empty when the reservation is Pending.</summary>
public sealed record ReservationOutcome(Reservation Reservation, IReadOnlyList<StockShortfall> Shortfalls);

/// <summary>
/// Stock held for one order. There is at most one reservation per order, which makes reserving idempotent.
/// It is all or nothing: if any line is short, the reservation is Rejected and no stock is held.
/// </summary>
public sealed class Reservation
{
    public const int MaxLines = 100;

    private readonly List<ReservationLine> _lines = [];

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public ReservationStatus Status { get; private set; }
    public IReadOnlyList<ReservationLine> Lines => _lines;

    /// <summary>When a pending reservation should be released if the order is not confirmed. Null unless it was Pending.</summary>
    public DateTime? ExpiresAt { get; private set; }

    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    /// <summary>Optimistic concurrency token, mapped to PostgreSQL's xmin system column.</summary>
    public uint Version { get; private set; }

    private Reservation() { } // EF Core

    /// <summary>
    /// Validates requested lines, merges lines for the same product and sorts them by product id.
    /// </summary>
    public static IReadOnlyList<ReservationLine> NormalizeLines(IEnumerable<(Guid ProductId, int Quantity)> lines)
    {
        var list = lines?.ToList() ?? [];
        if (list.Count == 0)
            throw new DomainException("A reservation needs at least one line.");
        if (list.Any(l => l.ProductId == Guid.Empty))
            throw new DomainException("Product id is required on every line.");
        if (list.Any(l => l.Quantity <= 0))
            throw new DomainException("Quantity must be greater than zero on every line.");

        var merged = list
            .GroupBy(l => l.ProductId)
            .Select(g => (ProductId: g.Key, Quantity: g.Sum(l => (long)l.Quantity)))
            .OrderBy(l => l.ProductId)
            .ToList();

        if (merged.Count > MaxLines)
            throw new DomainException($"A reservation can have at most {MaxLines} products.");
        if (merged.Any(l => l.Quantity > int.MaxValue))
            throw new DomainException("Quantity is too large.");

        return merged.Select(l => new ReservationLine(l.ProductId, (int)l.Quantity)).ToList();
    }

    /// <summary>
    /// Creates the reservation for an order and holds stock for every line, or holds nothing and returns it Rejected.
    /// </summary>
    /// <param name="stock">Stock items of the requested products. A missing product counts as zero available.</param>
    public static ReservationOutcome Place(
        Guid orderId,
        IReadOnlyList<ReservationLine> lines,
        IReadOnlyDictionary<Guid, StockItem> stock,
        DateTime utcNow,
        TimeSpan holdFor)
    {
        if (orderId == Guid.Empty)
            throw new DomainException("Order id is required.");
        if (lines.Count == 0)
            throw new DomainException("A reservation needs at least one line.");
        if (holdFor <= TimeSpan.Zero)
            throw new DomainException("Hold time must be positive.");

        var shortfalls = lines
            .Select(l => new StockShortfall(
                l.ProductId, l.Quantity, stock.TryGetValue(l.ProductId, out var item) ? item.Available : 0))
            .Where(s => s.Available < s.Requested)
            .ToList();

        var reservation = new Reservation
        {
            Id = Guid.NewGuid(),
            OrderId = orderId,
            Status = shortfalls.Count == 0 ? ReservationStatus.Pending : ReservationStatus.Rejected,
            ExpiresAt = shortfalls.Count == 0 ? utcNow + holdFor : null,
            CreatedAt = utcNow,
            UpdatedAt = utcNow,
        };
        reservation._lines.AddRange(lines.Select(l => new ReservationLine(l.ProductId, l.Quantity)));

        if (reservation.Status == ReservationStatus.Pending)
        {
            foreach (var line in reservation._lines)
                stock[line.ProductId].Reserve(line.Quantity, utcNow);
        }

        return new ReservationOutcome(reservation, shortfalls);
    }

    /// <summary>True if the lines match a normalized request; used to detect a reused order id with a different order.</summary>
    public bool HasSameLines(IReadOnlyList<ReservationLine> normalizedLines) =>
        _lines.Count == normalizedLines.Count &&
        _lines.OrderBy(l => l.ProductId)
            .Zip(normalizedLines)
            .All(p => p.First.ProductId == p.Second.ProductId && p.First.Quantity == p.Second.Quantity);

    /// <summary>Order confirmed: the held units leave stock. Committing twice does nothing.</summary>
    public void Commit(IReadOnlyDictionary<Guid, StockItem> stock, DateTime utcNow)
    {
        if (Status == ReservationStatus.Committed) return;
        if (Status != ReservationStatus.Pending)
            throw new ReservationStateException($"Reservation for order {OrderId} is {Status} and cannot be committed.");

        foreach (var line in _lines)
            stock[line.ProductId].CommitReserved(line.Quantity, utcNow);

        Status = ReservationStatus.Committed;
        ExpiresAt = null;
        UpdatedAt = utcNow;
    }

    /// <summary>
    /// Order cancelled: the held units become available again. Releasing twice, or releasing a rejected or expired
    /// reservation (nothing is held any more), does nothing.
    /// </summary>
    public void Release(IReadOnlyDictionary<Guid, StockItem> stock, DateTime utcNow)
    {
        if (Status is ReservationStatus.Released or ReservationStatus.Rejected or ReservationStatus.Expired) return;
        if (Status != ReservationStatus.Pending)
            throw new ReservationStateException($"Reservation for order {OrderId} is {Status} and cannot be released.");

        foreach (var line in _lines)
            stock[line.ProductId].ReleaseReserved(line.Quantity, utcNow);

        Status = ReservationStatus.Released;
        ExpiresAt = null;
        UpdatedAt = utcNow;
    }

    /// <summary>
    /// Safety net for orders that never finished: a pending reservation past its expiry time gives its units back.
    /// Returns false (and changes nothing) if it is not pending or not yet due.
    /// </summary>
    public bool Expire(IReadOnlyDictionary<Guid, StockItem> stock, DateTime utcNow)
    {
        if (Status != ReservationStatus.Pending || ExpiresAt > utcNow) return false;

        foreach (var line in _lines)
            stock[line.ProductId].ReleaseReserved(line.Quantity, utcNow);

        Status = ReservationStatus.Expired;
        ExpiresAt = null;
        UpdatedAt = utcNow;
        return true;
    }
}
