using Contracts.Inventory;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OrderService.Domain;
using OrderService.Infrastructure;

namespace OrderService.Application;

/// <summary>Placing and reading orders. Works on the DbContext directly (see ADR-0002).</summary>
public sealed class OrderPlacementService(
    OrderDbContext db, IProductCatalog catalog, TimeProvider clock, IOptions<SagaOptions> saga)
{
    /// <summary>
    /// Prices the order from ProductService, stores it as AwaitingStock and starts the saga by sending
    /// inventory.reserve through the outbox, in the same transaction.
    /// </summary>
    public async Task<OrderResponse> PlaceAsync(PlaceOrderRequest request, OrderCustomer customer, CancellationToken ct)
    {
        var productIds = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsAsync(productIds, ct);

        var now = clock.UtcNowForDb();
        var order = Order.Place(customer, request.Lines.Select(l => (l.ProductId, l.Quantity)), products, now, saga.Value.StockTimeout);

        db.Orders.Add(order);
        db.AddToOutbox(new ReserveInventory(order.Id,
            order.Lines.Select(l => new Contracts.Inventory.OrderLine(l.ProductId, l.Quantity)).ToList()), now);
        await db.SaveChangesAsync(ct);

        return OrderResponse.From(order);
    }

    /// <summary>Null if the order does not exist or belongs to someone else: a customer cannot tell the two apart.</summary>
    public async Task<OrderResponse?> GetAsync(Guid id, OrderReader reader, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, ct);
        return order is not null && reader.CanRead(order) ? OrderResponse.From(order) : null;
    }

    /// <summary>Newest first. Customers get their own orders; admins get everyone's.</summary>
    public async Task<PagedResponse<OrderResponse>> ListAsync(OrderQuery query, OrderReader reader, CancellationToken ct)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, OrderQuery.MaxPageSize);

        var orders = db.Orders.AsNoTracking();
        if (!reader.IsAdmin)
            orders = orders.Where(o => o.CustomerId == reader.UserId);
        if (query.Status is { } status)
            orders = orders.Where(o => o.Status == status);

        var total = await orders.CountAsync(ct);
        var items = await orders
            .OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResponse<OrderResponse>(items.Select(OrderResponse.From).ToList(), page, pageSize, total);
    }
}
