namespace ProductService.Domain;

/// <summary>A catalogue product and its current price. ProductService is the owner of this data.</summary>
public sealed class Product
{
    public const int SkuMaxLength = 64;
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 2000;
    public const string DefaultCurrency = "USD";

    public Guid Id { get; private set; }
    public string Sku { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }
    public decimal Price { get; private set; }
    public string Currency { get; private set; } = null!;
    public bool IsActive { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    /// <summary>Optimistic concurrency token, mapped to PostgreSQL's xmin system column.</summary>
    public uint Version { get; private set; }

    private Product() { } // EF Core

    public static Product Create(
        string sku, string name, string? description, decimal price, string? currency, DateTime utcNow)
    {
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Sku = NormalizeSku(sku),
            IsActive = true,
            CreatedAt = utcNow,
            UpdatedAt = utcNow,
        };
        product.SetDetails(name, description);
        product.SetPrice(price, currency);
        return product;
    }

    public static string NormalizeSku(string sku)
    {
        var normalized = sku?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalized.Length == 0)
            throw new DomainException("SKU is required.");
        if (normalized.Length > SkuMaxLength)
            throw new DomainException($"SKU must be at most {SkuMaxLength} characters.");
        return normalized;
    }

    public void UpdateDetails(string name, string? description, DateTime utcNow)
    {
        SetDetails(name, description);
        UpdatedAt = utcNow;
    }

    public void ChangePrice(decimal price, string? currency, DateTime utcNow)
    {
        SetPrice(price, currency);
        UpdatedAt = utcNow;
    }

    public void Deactivate(DateTime utcNow)
    {
        if (!IsActive) return;
        IsActive = false;
        UpdatedAt = utcNow;
    }

    public void Activate(DateTime utcNow)
    {
        if (IsActive) return;
        IsActive = true;
        UpdatedAt = utcNow;
    }

    private void SetDetails(string name, string? description)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        if (trimmedName.Length == 0)
            throw new DomainException("Name is required.");
        if (trimmedName.Length > NameMaxLength)
            throw new DomainException($"Name must be at most {NameMaxLength} characters.");

        var trimmedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmedDescription?.Length > DescriptionMaxLength)
            throw new DomainException($"Description must be at most {DescriptionMaxLength} characters.");

        Name = trimmedName;
        Description = trimmedDescription;
    }

    private void SetPrice(decimal price, string? currency)
    {
        if (price <= 0)
            throw new DomainException("Price must be greater than zero.");
        if (decimal.Round(price, 2) != price)
            throw new DomainException("Price can have at most 2 decimal places.");

        var code = string.IsNullOrWhiteSpace(currency) ? DefaultCurrency : currency.Trim().ToUpperInvariant();
        if (code.Length != 3 || !code.All(char.IsAsciiLetterUpper))
            throw new DomainException("Currency must be a 3-letter ISO 4217 code.");

        Price = price;
        Currency = code;
    }
}
