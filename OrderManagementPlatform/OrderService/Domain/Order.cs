namespace OrderService.Domain;

/// <summary>Where an order is in the saga (ADR-0007). Confirmed and Cancelled are final.</summary>
public enum OrderStatus
{
    /// <summary>inventory.reserve sent; waiting for InventoryService.</summary>
    AwaitingStock,

    /// <summary>Stock held, payment.process sent; waiting for PaymentService.</summary>
    AwaitingPayment,

    /// <summary>Paid; stock committed.</summary>
    Confirmed,

    /// <summary>Ended without a sale; any held stock is released.</summary>
    Cancelled,
}

/// <summary>Who placed the order, as their access token said (ADR-0013). Copied onto the order, like product prices.</summary>
public sealed record OrderCustomer(Guid Id, string Email);

/// <summary>Product details as ProductService gave them when the order was placed.</summary>
public sealed record ProductSnapshot(Guid ProductId, string Sku, string Name, decimal Price, string Currency, bool IsActive);

/// <summary>An order line. Name and price are copied from ProductService at placement and never change afterwards.</summary>
public sealed class OrderLine
{
    public Guid ProductId { get; private set; }
    public string Sku { get; private set; } = null!;
    public string ProductName { get; private set; } = null!;
    public decimal UnitPrice { get; private set; }
    public int Quantity { get; private set; }
    public decimal LineTotal => UnitPrice * Quantity;

    private OrderLine() { } // EF Core

    internal OrderLine(ProductSnapshot product, int quantity)
    {
        ProductId = product.ProductId;
        Sku = product.Sku;
        ProductName = product.Name;
        UnitPrice = product.Price;
        Quantity = quantity;
    }
}

/// <summary>
/// An order and its saga state. OrderService owns it and orchestrates the saga; each saga step is a method that
/// returns false when the message is a duplicate or arrives too late, so handlers can ignore it safely.
/// </summary>
public sealed class Order
{
    public const int MaxLines = 50;
    public const int MaxQuantityPerLine = 1000;
    public const int ReasonMaxLength = 500;
    public const int EmailMaxLength = 256;

    private readonly List<OrderLine> _lines = [];

    public Guid Id { get; private set; }

    /// <summary>The user who placed the order (IdentityService user id). Only they and admins can see it.</summary>
    public Guid CustomerId { get; private set; }

    /// <summary>The customer's email when the order was placed; sent with order events for notifications.</summary>
    public string CustomerEmail { get; private set; } = null!;

    public OrderStatus Status { get; private set; }
    public IReadOnlyList<OrderLine> Lines => _lines;
    public string Currency { get; private set; } = null!;
    public decimal Total { get; private set; }

    /// <summary>When the current waiting step times out (stock or payment). Null once the order is final.</summary>
    public DateTime? Deadline { get; private set; }

    public string? CancellationReason { get; private set; }
    public Guid? PaymentId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    /// <summary>Optimistic concurrency token (PostgreSQL xmin): a timeout and a reply racing on one order cannot both win.</summary>
    public uint Version { get; private set; }

    public bool IsFinal => Status is OrderStatus.Confirmed or OrderStatus.Cancelled;

    private Order() { } // EF Core

    /// <summary>
    /// Creates an order in <see cref="OrderStatus.AwaitingStock"/>. Lines for the same product are merged.
    /// Every product must exist, be active and use the same currency.
    /// </summary>
    public static Order Place(
        OrderCustomer customer,
        IEnumerable<(Guid ProductId, int Quantity)> requestedLines,
        IReadOnlyDictionary<Guid, ProductSnapshot> products,
        DateTime utcNow,
        TimeSpan stockTimeout)
    {
        if (customer.Id == Guid.Empty)
            throw new DomainException("An order needs a customer.");
        var email = customer.Email?.Trim() ?? "";
        if (email.Length == 0 || email.Length > EmailMaxLength)
            throw new DomainException("The customer's email is missing or too long.");

        var requested = requestedLines?.ToList() ?? [];
        if (requested.Count == 0)
            throw new DomainException("An order needs at least one line.");
        if (requested.Any(l => l.Quantity <= 0))
            throw new DomainException("Quantity must be greater than zero on every line.");

        var merged = requested
            .GroupBy(l => l.ProductId)
            .Select(g => (ProductId: g.Key, Quantity: g.Sum(l => (long)l.Quantity)))
            .ToList();
        if (merged.Count > MaxLines)
            throw new DomainException($"An order can have at most {MaxLines} products.");
        if (merged.Any(l => l.Quantity > MaxQuantityPerLine))
            throw new DomainException($"At most {MaxQuantityPerLine} units per product.");

        var lines = new List<OrderLine>();
        foreach (var (productId, quantity) in merged)
        {
            if (!products.TryGetValue(productId, out var product))
                throw new DomainException($"Product {productId} does not exist.");
            if (!product.IsActive)
                throw new DomainException($"Product {product.Sku} is no longer sold.");
            lines.Add(new OrderLine(product, (int)quantity));
        }

        var currencies = lines.Select(l => products[l.ProductId].Currency).Distinct().ToList();
        if (currencies.Count > 1)
            throw new DomainException($"All products must have the same currency; found {string.Join(", ", currencies)}.");

        var order = new Order
        {
            Id = Guid.CreateVersion7(utcNow),
            CustomerId = customer.Id,
            CustomerEmail = email,
            Status = OrderStatus.AwaitingStock,
            Currency = currencies[0],
            Total = lines.Sum(l => l.LineTotal),
            Deadline = utcNow + stockTimeout,
            CreatedAt = utcNow,
            UpdatedAt = utcNow,
        };
        order._lines.AddRange(lines);
        return order;
    }

    /// <summary>inventory.reserved: move on to payment. Next: send payment.process.</summary>
    public bool StockReserved(DateTime utcNow, TimeSpan paymentTimeout)
    {
        if (Status != OrderStatus.AwaitingStock) return false;
        Status = OrderStatus.AwaitingPayment;
        Deadline = utcNow + paymentTimeout;
        UpdatedAt = utcNow;
        return true;
    }

    /// <summary>inventory.reservation-failed: nothing was held, so no compensation. Next: publish order.cancelled.</summary>
    public bool StockUnavailable(DateTime utcNow) =>
        Status == OrderStatus.AwaitingStock && Cancel("Not enough stock.", utcNow);

    /// <summary>payment.completed: the order is done. Next: send inventory.commit, publish order.confirmed.</summary>
    public bool PaymentSucceeded(Guid paymentId, DateTime utcNow)
    {
        if (Status != OrderStatus.AwaitingPayment) return false;
        Status = OrderStatus.Confirmed;
        PaymentId = paymentId;
        Deadline = null;
        UpdatedAt = utcNow;
        return true;
    }

    /// <summary>payment.failed: compensate. Next: send inventory.release, publish order.cancelled.</summary>
    public bool PaymentFailed(string reason, DateTime utcNow) =>
        Status == OrderStatus.AwaitingPayment && Cancel($"Payment failed: {reason}", utcNow);

    /// <summary>
    /// inventory.reservation-expired: InventoryService already gave the stock back, so the order cannot be fulfilled.
    /// Next: publish order.cancelled (no release needed).
    /// </summary>
    public bool ReservationExpired(DateTime utcNow) =>
        (Status is OrderStatus.AwaitingStock or OrderStatus.AwaitingPayment) && Cancel("Stock reservation expired.", utcNow);

    /// <summary>
    /// The current step took too long (ADR-0010). Next: send inventory.release (stock may be held, or arrive later;
    /// releasing nothing is harmless) and publish order.cancelled.
    /// </summary>
    public bool TimeOut(DateTime utcNow)
    {
        if (IsFinal || Deadline > utcNow) return false;
        var step = Status == OrderStatus.AwaitingStock ? "stock" : "payment";
        return Cancel($"Timed out waiting for {step}.", utcNow);
    }

    private bool Cancel(string reason, DateTime utcNow)
    {
        Status = OrderStatus.Cancelled;
        CancellationReason = reason.Length > ReasonMaxLength ? reason[..ReasonMaxLength] : reason;
        Deadline = null;
        UpdatedAt = utcNow;
        return true;
    }
}
