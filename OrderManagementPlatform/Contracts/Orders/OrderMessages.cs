using Contracts.Messaging;

namespace Contracts.Orders;

// ---- Events (OrderService -> subscribers, for example NotificationService) ----
// OrderService orchestrates the saga with commands, so other services do not need to react to these.
// The customer and amount fields were added later (ADR-0013): they are null in events published before that.

/// <summary>The saga finished successfully: stock committed, payment taken.</summary>
public sealed record OrderConfirmed(
    Guid OrderId,
    Guid? CustomerId = null,
    string? CustomerEmail = null,
    decimal? Total = null,
    string? Currency = null) : IEvent
{
    public static string Name => "order.confirmed";
}

/// <summary>The saga ended without an order: no stock or payment failed. Any held stock has been released.</summary>
public sealed record OrderCancelled(
    Guid OrderId,
    string Reason,
    Guid? CustomerId = null,
    string? CustomerEmail = null,
    decimal? Total = null,
    string? Currency = null) : IEvent
{
    public static string Name => "order.cancelled";
}
