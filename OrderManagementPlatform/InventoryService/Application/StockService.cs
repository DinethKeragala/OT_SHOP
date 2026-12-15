using InventoryService.Domain;
using InventoryService.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace InventoryService.Application;

/// <summary>Use cases for stock levels. Works on the DbContext directly (see ADR-0002).</summary>
public sealed class StockService(InventoryDbContext db, TimeProvider clock)
{
    public const int MaxBatchSize = 100;

    public Task<StockItemResponse> CreateAsync(CreateStockItemRequest request, CancellationToken ct) =>
        db.RetryOnConflictAsync(async () =>
        {
            var item = StockItem.Create(request.ProductId, request.Quantity, clock.UtcNowForDb());

            if (await db.StockItems.AnyAsync(s => s.ProductId == item.ProductId, ct))
                throw new ConflictException($"Stock for product {item.ProductId} already exists. Use an adjustment to change it.");

            db.StockItems.Add(item);
            await db.SaveChangesAsync(ct);
            return StockItemResponse.From(item);
        }, ct);

    public async Task<StockItemResponse?> GetAsync(Guid productId, CancellationToken ct)
    {
        var item = await db.StockItems.AsNoTracking().FirstOrDefaultAsync(s => s.ProductId == productId, ct);
        return item is null ? null : StockItemResponse.From(item);
    }

    /// <summary>Stock for several products at once (for example, an order's lines). Unknown products are left out.</summary>
    public async Task<IReadOnlyList<StockItemResponse>> GetManyAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        var ids = productIds.Distinct().ToList();
        if (ids.Count == 0)
            throw new DomainException("Give at least one productIds value.");
        if (ids.Count > MaxBatchSize)
            throw new DomainException($"At most {MaxBatchSize} products per request.");

        return await db.StockItems.AsNoTracking()
            .Where(s => ids.Contains(s.ProductId))
            .OrderBy(s => s.ProductId)
            .Select(s => StockItemResponse.From(s))
            .ToListAsync(ct);
    }

    /// <summary>Changes on-hand stock. A delta is safe to re-apply after a lost race, so conflicts are retried.</summary>
    public Task<StockItemResponse?> AdjustAsync(Guid productId, AdjustStockRequest request, CancellationToken ct) =>
        db.RetryOnConflictAsync(async () =>
        {
            var item = await db.StockItems.FirstOrDefaultAsync(s => s.ProductId == productId, ct);
            if (item is null) return null;

            item.Adjust(request.Delta, clock.UtcNowForDb());
            await db.SaveChangesAsync(ct);
            return StockItemResponse.From(item);
        }, ct);
}
