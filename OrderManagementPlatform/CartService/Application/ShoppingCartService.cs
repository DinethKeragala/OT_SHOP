using CartService.Domain;
using CartService.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CartService.Application;

/// <summary>Reading and changing the caller's cart. Works on the DbContext directly (ADR-0002).</summary>
public sealed class ShoppingCartService(CartDbContext db, IProductCatalog catalog, TimeProvider clock)
{
    public async Task<CartResponse> GetAsync(Guid customerId, CancellationToken ct)
    {
        var cart = await db.Carts.AsNoTracking().FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);
        return await ViewAsync(cart, ct);
    }

    /// <summary>Adds units of a product that exists and is sold. The same product again adds to its line.</summary>
    public async Task<CartResponse> AddAsync(Guid customerId, AddItemRequest request, CancellationToken ct)
    {
        await EnsureSellableAsync(request.ProductId, ct);
        var cart = await LoadOrCreateAsync(customerId, ct);
        cart.Add(request.ProductId, request.Quantity, Now());
        await db.SaveChangesAsync(ct);
        return await ViewAsync(cart, ct);
    }

    /// <summary>Sets the quantity of a product; zero removes it.</summary>
    public async Task<CartResponse> SetQuantityAsync(Guid customerId, Guid productId, int quantity, CancellationToken ct)
    {
        if (quantity > 0) await EnsureSellableAsync(productId, ct);
        var cart = await LoadOrCreateAsync(customerId, ct);
        cart.SetQuantity(productId, quantity, Now());
        if (!cart.IsEmpty || db.Entry(cart).State != EntityState.Added)
            await db.SaveChangesAsync(ct);
        return await ViewAsync(cart, ct);
    }

    /// <summary>Removes a product. Returns null if it was not in the cart.</summary>
    public async Task<CartResponse?> RemoveAsync(Guid customerId, Guid productId, CancellationToken ct)
    {
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);
        if (cart is null || !cart.Remove(productId, Now())) return null;
        await db.SaveChangesAsync(ct);
        return await ViewAsync(cart, ct);
    }

    /// <summary>Deletes the cart. Doing it again is harmless.</summary>
    public Task ClearAsync(Guid customerId, CancellationToken ct) =>
        db.Carts.Where(c => c.CustomerId == customerId).ExecuteDeleteAsync(ct);

    private async Task<Cart> LoadOrCreateAsync(Guid customerId, CancellationToken ct)
    {
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);
        if (cart is null)
        {
            cart = Cart.Create(customerId, Now());
            db.Carts.Add(cart);
        }
        return cart;
    }

    private async Task EnsureSellableAsync(Guid productId, CancellationToken ct)
    {
        var products = await catalog.GetProductsAsync([productId], ct);
        if (!products.TryGetValue(productId, out var product))
            throw new DomainException($"Product {productId} does not exist.");
        if (!product.IsActive)
            throw new DomainException($"Product {product.Sku} is no longer sold.");
    }

    /// <summary>The cart with current product details. Still answers, without details, if ProductService is down.</summary>
    private async Task<CartResponse> ViewAsync(Cart? cart, CancellationToken ct)
    {
        if (cart is null || cart.IsEmpty)
            return new CartResponse([], 0, 0m, null, true, cart?.UpdatedAt);

        IReadOnlyDictionary<Guid, ProductInfo>? products;
        try
        {
            products = await catalog.GetProductsAsync(cart.Lines.Select(l => l.ProductId).ToList(), ct);
        }
        catch (ProductCatalogUnavailableException)
        {
            products = null;
        }

        var lines = cart.Lines.Select(l =>
        {
            var p = products?.GetValueOrDefault(l.ProductId);
            return p is null
                ? new CartLineResponse(l.ProductId, l.Quantity, null, null, null, null, null, Available: products is null)
                : new CartLineResponse(l.ProductId, l.Quantity, p.Sku, p.Name, p.Price, p.Currency, p.Price * l.Quantity, p.IsActive);
        }).ToList();

        var priced = lines.Where(l => l.Available && l.LineTotal is not null).ToList();
        var currencies = priced.Select(l => l.Currency).Distinct().ToList();
        var (total, currency) = products is not null && currencies.Count <= 1
            ? (priced.Sum(l => l.LineTotal!.Value), currencies.FirstOrDefault())
            : ((decimal?)null, (string?)null);

        return new CartResponse(lines, cart.Lines.Sum(l => l.Quantity), total, currency, products is not null, cart.UpdatedAt);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
