namespace CartService.Domain;

/// <summary>A product and how many of it. Name and price are not stored: they are read from ProductService when shown.</summary>
public sealed class CartLine
{
    public Guid ProductId { get; private set; }
    public int Quantity { get; internal set; }

    private CartLine() { } // EF Core

    internal CartLine(Guid productId, int quantity)
    {
        ProductId = productId;
        Quantity = quantity;
    }
}

/// <summary>
/// One cart per customer. The limits match OrderService's, so a cart that is valid here is not refused at checkout
/// for its size.
/// </summary>
public sealed class Cart
{
    public const int MaxLines = 50;              // OrderService: Order.MaxLines
    public const int MaxQuantityPerLine = 1000;  // OrderService: Order.MaxQuantityPerLine

    private readonly List<CartLine> _lines = [];

    /// <summary>The IdentityService user id (<c>sub</c>) of the owner. Also the key: one cart per customer.</summary>
    public Guid CustomerId { get; private set; }

    public IReadOnlyList<CartLine> Lines => _lines;
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    /// <summary>Optimistic concurrency (PostgreSQL xmin): two requests changing one cart cannot both win.</summary>
    public uint Version { get; private set; }

    public bool IsEmpty => _lines.Count == 0;

    private Cart() { } // EF Core

    public static Cart Create(Guid customerId, DateTime utcNow)
    {
        if (customerId == Guid.Empty) throw new DomainException("A cart needs a customer.");
        return new Cart { CustomerId = customerId, CreatedAt = utcNow, UpdatedAt = utcNow };
    }

    /// <summary>Adds units of a product. A product already in the cart gets the units added to its line.</summary>
    public void Add(Guid productId, int quantity, DateTime utcNow)
    {
        if (quantity <= 0) throw new DomainException("Quantity must be greater than zero.");
        var current = Find(productId)?.Quantity ?? 0;
        SetQuantity(productId, (int)Math.Min((long)current + quantity, int.MaxValue), utcNow);
    }

    /// <summary>Sets how many units of a product are in the cart. Zero removes the line.</summary>
    public void SetQuantity(Guid productId, int quantity, DateTime utcNow)
    {
        if (productId == Guid.Empty) throw new DomainException("A product id is required.");
        if (quantity < 0) throw new DomainException("Quantity cannot be negative.");
        if (quantity > MaxQuantityPerLine) throw new DomainException($"At most {MaxQuantityPerLine} units per product.");

        var line = Find(productId);
        if (quantity == 0)
        {
            if (line is not null) Remove(productId, utcNow);
            return;
        }

        if (line is null)
        {
            if (_lines.Count >= MaxLines) throw new DomainException($"A cart can hold at most {MaxLines} products.");
            _lines.Add(new CartLine(productId, quantity));
        }
        else
        {
            line.Quantity = quantity;
        }
        UpdatedAt = utcNow;
    }

    /// <summary>Removes a product. Returns false if it was not in the cart.</summary>
    public bool Remove(Guid productId, DateTime utcNow)
    {
        var removed = _lines.RemoveAll(l => l.ProductId == productId) > 0;
        if (removed) UpdatedAt = utcNow;
        return removed;
    }

    public void Clear(DateTime utcNow)
    {
        if (IsEmpty) return;
        _lines.Clear();
        UpdatedAt = utcNow;
    }

    /// <summary>
    /// After checkout: takes out the units that were ordered. Units added while the checkout was running stay,
    /// because they were not part of the order.
    /// </summary>
    public void RemoveOrdered(IEnumerable<(Guid ProductId, int Quantity)> ordered, DateTime utcNow)
    {
        foreach (var (productId, quantity) in ordered)
        {
            var line = Find(productId);
            if (line is null) continue;
            if (line.Quantity <= quantity) _lines.Remove(line);
            else line.Quantity -= quantity;
        }
        UpdatedAt = utcNow;
    }

    private CartLine? Find(Guid productId) => _lines.FirstOrDefault(l => l.ProductId == productId);
}
