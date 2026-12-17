using Contracts.Orders;
using Messaging.Consuming;
using NotificationService.Application;
using NotificationService.Domain;

namespace NotificationService.Consumers;

/// <summary>order.confirmed → "your order is confirmed" email.</summary>
public sealed class OrderConfirmedHandler(NotificationDispatcher dispatcher) : IMessageHandler<OrderConfirmed>
{
    public Task HandleAsync(OrderConfirmed e, MessageContext context, CancellationToken ct) =>
        dispatcher.DispatchAsync(NotificationType.OrderConfirmed, e.OrderId, e.CustomerEmail,
            to => EmailTemplates.OrderConfirmed(to, e.OrderId, e.Total, e.Currency), context, ct);
}

/// <summary>order.cancelled → "your order was cancelled" email with the reason.</summary>
public sealed class OrderCancelledHandler(NotificationDispatcher dispatcher) : IMessageHandler<OrderCancelled>
{
    public Task HandleAsync(OrderCancelled e, MessageContext context, CancellationToken ct) =>
        dispatcher.DispatchAsync(NotificationType.OrderCancelled, e.OrderId, e.CustomerEmail,
            to => EmailTemplates.OrderCancelled(to, e.OrderId, e.Reason, e.Total, e.Currency), context, ct);
}
