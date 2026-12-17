using Contracts.Inventory;
using Contracts.Orders;
using Contracts.Payment;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OrderService.Domain;
using OrderService.Infrastructure;

namespace OrderService.Application;

/// <summary>
/// The saga orchestrator (ADR-0007): reacts to replies from InventoryService and PaymentService and to timeouts,
/// moves the order on, and sends the next commands. The order change and the outgoing messages are saved in one
/// transaction (outbox). Duplicate or late replies change nothing, which makes every reaction idempotent.
/// A concurrent change to the same order throws DbUpdateConcurrencyException; the message is then retried.
/// </summary>
public sealed class OrderSaga(OrderDbContext db, TimeProvider clock, IOptions<SagaOptions> options, ILogger<OrderSaga> logger)
{
    public Task OnInventoryReservedAsync(InventoryReserved e, CancellationToken ct) =>
        ReactAsync(e.OrderId, (order, now) =>
        {
            if (!order.StockReserved(now, options.Value.PaymentTimeout)) return false;
            db.AddToOutbox(new ProcessPayment(order.Id, order.Total, order.Currency), now);
            return true;
        }, ct);

    public Task OnInventoryReservationFailedAsync(InventoryReservationFailed e, CancellationToken ct) =>
        ReactAsync(e.OrderId, (order, now) =>
        {
            if (!order.StockUnavailable(now)) return false;
            PublishCancelled(order, now);
            return true;
        }, ct);

    public Task OnInventoryReservationExpiredAsync(InventoryReservationExpired e, CancellationToken ct) =>
        ReactAsync(e.OrderId, (order, now) =>
        {
            if (!order.ReservationExpired(now)) return false;
            PublishCancelled(order, now); // stock is already back in Inventory: nothing to release
            return true;
        }, ct);

    public Task OnPaymentCompletedAsync(PaymentCompleted e, CancellationToken ct) =>
        ReactAsync(e.OrderId, (order, now) =>
        {
            if (!order.PaymentSucceeded(e.PaymentId, now))
            {
                if (order.Status == OrderStatus.Cancelled)
                    // Paid after the order was cancelled (for example after a timeout). Needs a refund, which belongs
                    // to the payment feature (docs: Order Saga, open questions).
                    logger.LogError("Payment {PaymentId} completed for cancelled order {OrderId}: refund needed.",
                        e.PaymentId, order.Id);
                return false;
            }
            db.AddToOutbox(new CommitInventory(order.Id), now);
            db.AddToOutbox(new OrderConfirmed(order.Id, order.CustomerId, order.CustomerEmail, order.Total, order.Currency), now);
            return true;
        }, ct);

    public Task OnPaymentFailedAsync(PaymentFailed e, CancellationToken ct) =>
        ReactAsync(e.OrderId, (order, now) =>
        {
            if (!order.PaymentFailed(e.Reason, now)) return false;
            db.AddToOutbox(new ReleaseInventory(order.Id, order.CancellationReason!), now); // compensation
            PublishCancelled(order, now);
            return true;
        }, ct);

    /// <summary>Cancels orders whose current step passed its deadline (ADR-0010). Returns how many were cancelled.</summary>
    public async Task<int> TimeOutDueAsync(int maxCount, CancellationToken ct)
    {
        var now = clock.UtcNowForDb();
        var due = await db.Orders.AsNoTracking()
            .Where(o => (o.Status == OrderStatus.AwaitingStock || o.Status == OrderStatus.AwaitingPayment) && o.Deadline <= now)
            .OrderBy(o => o.Deadline)
            .Select(o => o.Id)
            .Take(maxCount)
            .ToListAsync(ct);

        var cancelled = 0;
        foreach (var orderId in due)
        {
            try
            {
                var changed = await ReactAsync(orderId, (order, time) =>
                {
                    if (!order.TimeOut(time)) return false;
                    // Stock may be held, or the reserve command may still be on its way: release either way.
                    db.AddToOutbox(new ReleaseInventory(order.Id, order.CancellationReason!), time);
                    PublishCancelled(order, time);
                    return true;
                }, ct);
                if (changed) cancelled++;
            }
            catch (DbUpdateConcurrencyException)
            {
                // A reply changed the order at the same moment; it is no longer due, or the next run handles it.
                logger.LogInformation("Order {OrderId} changed while timing out; skipped.", orderId);
            }
            db.ChangeTracker.Clear();
        }
        return cancelled;
    }

    private void PublishCancelled(Order order, DateTime now) =>
        db.AddToOutbox(new OrderCancelled(order.Id, order.CancellationReason!,
            order.CustomerId, order.CustomerEmail, order.Total, order.Currency), now);

    /// <param name="react">Changes the order and adds outgoing messages; returns false if there was nothing to do.</param>
    /// <returns>True if the order changed and was saved.</returns>
    private async Task<bool> ReactAsync(Guid orderId, Func<Order, DateTime, bool> react, CancellationToken ct)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
        {
            // For example a reservation made directly through InventoryService's HTTP API: not one of our orders.
            logger.LogInformation("Ignoring saga message for unknown order {OrderId}.", orderId);
            return false;
        }

        var status = order.Status;
        if (!react(order, clock.UtcNowForDb()))
        {
            logger.LogInformation("Order {OrderId} is {Status}; duplicate or late message ignored.", orderId, status);
            return false;
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Order {OrderId}: {From} -> {To}.", orderId, status, order.Status);
        return true;
    }
}
