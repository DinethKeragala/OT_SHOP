using Contracts.Inventory;
using Contracts.Payment;
using Messaging.Consuming;
using OrderService.Application;

namespace OrderService.Consumers;

// Thin message adapters: each reply event goes to the saga orchestrator. A lost race on the order
// (DbUpdateConcurrencyException) or a database outage throws, and the consumer retries the message.

public sealed class InventoryReservedHandler(OrderSaga saga) : IMessageHandler<InventoryReserved>
{
    public Task HandleAsync(InventoryReserved message, MessageContext context, CancellationToken ct) =>
        saga.OnInventoryReservedAsync(message, ct);
}

public sealed class InventoryReservationFailedHandler(OrderSaga saga) : IMessageHandler<InventoryReservationFailed>
{
    public Task HandleAsync(InventoryReservationFailed message, MessageContext context, CancellationToken ct) =>
        saga.OnInventoryReservationFailedAsync(message, ct);
}

public sealed class InventoryReservationExpiredHandler(OrderSaga saga) : IMessageHandler<InventoryReservationExpired>
{
    public Task HandleAsync(InventoryReservationExpired message, MessageContext context, CancellationToken ct) =>
        saga.OnInventoryReservationExpiredAsync(message, ct);
}

public sealed class PaymentCompletedHandler(OrderSaga saga) : IMessageHandler<PaymentCompleted>
{
    public Task HandleAsync(PaymentCompleted message, MessageContext context, CancellationToken ct) =>
        saga.OnPaymentCompletedAsync(message, ct);
}

public sealed class PaymentFailedHandler(OrderSaga saga) : IMessageHandler<PaymentFailed>
{
    public Task HandleAsync(PaymentFailed message, MessageContext context, CancellationToken ct) =>
        saga.OnPaymentFailedAsync(message, ct);
}
