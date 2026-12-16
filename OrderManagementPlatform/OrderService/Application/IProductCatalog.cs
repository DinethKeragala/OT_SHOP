using OrderService.Domain;

namespace OrderService.Application;

/// <summary>
/// Reads current product data from ProductService, which owns names and prices (ADR-0009).
/// An interface because it crosses a service boundary over HTTP; tests replace it.
/// </summary>
public interface IProductCatalog
{
    /// <summary>Products by id. Unknown ids are left out. Throws <see cref="ProductCatalogUnavailableException"/> if ProductService cannot answer.</summary>
    Task<IReadOnlyDictionary<Guid, ProductSnapshot>> GetProductsAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct);
}

/// <summary>ProductService is down or failing, so no order can be priced now (503).</summary>
public sealed class ProductCatalogUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
