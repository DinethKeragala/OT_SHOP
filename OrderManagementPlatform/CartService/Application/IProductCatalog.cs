namespace CartService.Application;

/// <summary>A product as ProductService has it now.</summary>
public sealed record ProductInfo(Guid ProductId, string Sku, string Name, decimal Price, string Currency, bool IsActive);

/// <summary>Reads products from ProductService. Products that do not exist are left out of the result.</summary>
public interface IProductCatalog
{
    /// <exception cref="ProductCatalogUnavailableException">ProductService could not be reached.</exception>
    Task<IReadOnlyDictionary<Guid, ProductInfo>> GetProductsAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct);
}

public sealed class ProductCatalogUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
