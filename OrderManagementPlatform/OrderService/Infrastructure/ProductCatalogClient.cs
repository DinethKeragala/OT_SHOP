using System.Net;
using OrderService.Application;
using OrderService.Domain;

namespace OrderService.Infrastructure;

/// <summary>Reads products from ProductService's HTTP API (GET /api/products/{id}), one request per product, in parallel.</summary>
internal sealed class ProductCatalogClient(HttpClient http, ILogger<ProductCatalogClient> logger) : IProductCatalog
{
    private sealed record ProductDto(Guid Id, string Sku, string Name, decimal Price, string Currency, bool IsActive);

    public async Task<IReadOnlyDictionary<Guid, ProductSnapshot>> GetProductsAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        var products = await Task.WhenAll(productIds.Select(id => GetAsync(id, ct)));
        return products.OfType<ProductSnapshot>().ToDictionary(p => p.ProductId);
    }

    private async Task<ProductSnapshot?> GetAsync(Guid id, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync($"api/products/{id}", ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();

            var p = await response.Content.ReadFromJsonAsync<ProductDto>(ct)
                ?? throw new ProductCatalogUnavailableException($"ProductService returned no body for product {id}.");
            return new ProductSnapshot(p.Id, p.Sku, p.Name, p.Price, p.Currency, p.IsActive);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("ProductService lookup for {ProductId} failed: {Error}", id, ex.Message);
            throw new ProductCatalogUnavailableException("ProductService is not available. Try again later.", ex);
        }
    }
}
