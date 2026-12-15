using Microsoft.EntityFrameworkCore;
using Npgsql;
using ProductService.Domain;
using ProductService.Infrastructure;

namespace ProductService.Application;

/// <summary>Use cases for the product catalogue. Works on the DbContext directly (see ADR-0002).</summary>
public sealed class ProductCatalogService(ProductDbContext db, TimeProvider clock)
{
    // Truncated to microseconds (PostgreSQL timestamp precision) so responses match what is stored.
    private DateTime UtcNow
    {
        get
        {
            var now = clock.GetUtcNow().UtcDateTime;
            return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
        }
    }

    public async Task<ProductResponse> CreateAsync(CreateProductRequest request, CancellationToken ct)
    {
        var product = Product.Create(
            request.Sku, request.Name, request.Description, request.Price, request.Currency, UtcNow);

        if (await db.Products.AnyAsync(p => p.Sku == product.Sku, ct))
            throw DuplicateSku(product.Sku);

        db.Products.Add(product);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two concurrent creates with the same SKU: the unique index is the final guard.
            throw DuplicateSku(product.Sku);
        }

        return ProductResponse.From(product);
    }

    public async Task<ProductResponse?> GetByIdAsync(Guid id, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        return product is null ? null : ProductResponse.From(product);
    }

    public async Task<ProductResponse?> GetBySkuAsync(string sku, CancellationToken ct)
    {
        var normalized = Product.NormalizeSku(sku);
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Sku == normalized, ct);
        return product is null ? null : ProductResponse.From(product);
    }

    public async Task<PagedResponse<ProductResponse>> ListAsync(ProductQuery query, CancellationToken ct)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, ProductQuery.MaxPageSize);

        var products = db.Products.AsNoTracking();
        if (!query.IncludeInactive)
            products = products.Where(p => p.IsActive);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLike(query.Search.Trim())}%";
            products = products.Where(p => EF.Functions.ILike(p.Name, pattern) || EF.Functions.ILike(p.Sku, pattern));
        }

        var total = await products.CountAsync(ct);
        var items = await products
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => ProductResponse.From(p))
            .ToListAsync(ct);

        return new PagedResponse<ProductResponse>(items, page, pageSize, total);
    }

    public Task<ProductResponse?> UpdateDetailsAsync(Guid id, UpdateProductRequest request, CancellationToken ct) =>
        ModifyAsync(id, p => p.UpdateDetails(request.Name, request.Description, UtcNow), ct);

    public Task<ProductResponse?> ChangePriceAsync(Guid id, ChangePriceRequest request, CancellationToken ct) =>
        ModifyAsync(id, p => p.ChangePrice(request.Price, request.Currency, UtcNow), ct);

    public Task<ProductResponse?> DeactivateAsync(Guid id, CancellationToken ct) =>
        ModifyAsync(id, p => p.Deactivate(UtcNow), ct);

    public Task<ProductResponse?> ActivateAsync(Guid id, CancellationToken ct) =>
        ModifyAsync(id, p => p.Activate(UtcNow), ct);

    /// <summary>Loads, changes and saves a product. A concurrent edit raises DbUpdateConcurrencyException (409).</summary>
    private async Task<ProductResponse?> ModifyAsync(Guid id, Action<Product> change, CancellationToken ct)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return null;

        change(product);
        await db.SaveChangesAsync(ct);
        return ProductResponse.From(product);
    }

    private static ConflictException DuplicateSku(string sku) => new($"A product with SKU '{sku}' already exists.");

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
