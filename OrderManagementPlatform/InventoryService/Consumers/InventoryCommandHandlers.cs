using Contracts.Inventory;
using InventoryService.Application;
using InventoryService.Domain;
using Messaging.Consuming;

namespace InventoryService.Consumers;

// Thin message adapters, like controllers: map the command, call the use case. Business errors that retrying cannot
// fix become PoisonMessageException (dead-letter queue); anything else (database down, lost race) is retried.

/// <summary>inventory.reserve → reserve; the reply event goes out through the outbox.</summary>
public sealed class ReserveInventoryHandler(ReservationService reservations) : IMessageHandler<ReserveInventory>
{
    public async Task HandleAsync(ReserveInventory message, MessageContext context, CancellationToken ct)
    {
        var request = new ReserveStockRequest(message.OrderId,
            (message.Lines ?? []).Select(l => new ReservationLineRequest(l.ProductId, l.Quantity)).ToList());
        try
        {
            await reservations.ReserveAsync(request, ct);
        }
        catch (Exception ex) when (ex is DomainException or ConflictException)
        {
            throw new PoisonMessageException(ex.Message, ex);
        }
    }
}

/// <summary>inventory.commit → the held units leave stock.</summary>
public sealed class CommitInventoryHandler(ReservationService reservations) : IMessageHandler<CommitInventory>
{
    public async Task HandleAsync(CommitInventory message, MessageContext context, CancellationToken ct)
    {
        try
        {
            if (!await reservations.CommitAsync(message.OrderId, ct))
                throw new PoisonMessageException($"Order {message.OrderId} has no reservation to commit.");
        }
        catch (Exception ex) when (ex is ReservationStateException or DomainException)
        {
            // For example committing a reservation that already expired: needs a person (docs: Order Saga).
            throw new PoisonMessageException(ex.Message, ex);
        }
    }
}

/// <summary>inventory.release → the held units become available again (compensation).</summary>
public sealed class ReleaseInventoryHandler(ReservationService reservations, ILogger<ReleaseInventoryHandler> logger)
    : IMessageHandler<ReleaseInventory>
{
    public async Task HandleAsync(ReleaseInventory message, MessageContext context, CancellationToken ct)
    {
        try
        {
            // No reservation: the order was cancelled before its reserve command was handled. Nothing is held now;
            // if the reserve command arrives later, the expiry job frees that stock.
            if (!await reservations.ReleaseAsync(message.OrderId, ct))
                logger.LogWarning("Release for order {OrderId} ignored: no reservation.", message.OrderId);
        }
        catch (Exception ex) when (ex is ReservationStateException or DomainException)
        {
            throw new PoisonMessageException(ex.Message, ex);
        }
    }
}
