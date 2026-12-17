using CartService.Domain;
using CartService.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CartService.Application;

/// <summary>Turns the cart into an order in OrderService (ADR-0014).</summary>
public sealed class CheckoutService(CartDbContext db, IOrderPlacement orders, TimeProvider clock, ILogger<CheckoutService> logger)
{
    private const int CleanupAttempts = 3;

    /// <summary>
    /// Sends the cart's lines to OrderService with the caller's token. Only when OrderService accepts the order
    /// are the ordered units taken out of the cart; if it refuses or cannot be reached, the cart stays as it was.
    /// </summary>
    public async Task<PlacedOrder> CheckoutAsync(Guid customerId, string authorization, CancellationToken ct)
    {
        var cart = await db.Carts.AsNoTracking().FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);
        if (cart is null || cart.IsEmpty) throw new DomainException("The cart is empty.");

        var lines = cart.Lines.Select(l => (l.ProductId, l.Quantity)).ToList();
        var placed = await orders.PlaceAsync(lines, authorization, ct);

        // The order exists now: finish even if the client has gone away.
        await RemoveOrderedAsync(customerId, lines, placed.OrderId);
        return placed;
    }

    private async Task RemoveOrderedAsync(Guid customerId, List<(Guid ProductId, int Quantity)> ordered, Guid orderId)
    {
        for (var attempt = 1; attempt <= CleanupAttempts; attempt++)
        {
            try
            {
                var cart = await db.Carts.FirstOrDefaultAsync(c => c.CustomerId == customerId);
                if (cart is null) return;
                cart.RemoveOrdered(ordered, clock.GetUtcNow().UtcDateTime);
                await db.SaveChangesAsync();
                return;
            }
            catch (DbUpdateConcurrencyException)
            {
                // The cart changed during checkout (for example an item added in another tab): reload and try again.
                db.ChangeTracker.Clear();
            }
        }
        logger.LogWarning("Order {OrderId} was placed but the cart of customer {CustomerId} could not be updated; ordered items are still in it.",
            orderId, customerId);
    }
}
