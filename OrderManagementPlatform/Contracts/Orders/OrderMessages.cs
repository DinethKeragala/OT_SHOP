using Contracts.Messaging;

namespace Contracts.Orders;

// ---- Events (OrderService -> subscribers, for example NotificationService) ----
// OrderService orchestrates the saga with commands, so other services do not need to react to these.

/// <summary>The saga finished successfully: stock committed, payment taken.</summary>
public sealed record OrderConfirmed(Guid OrderId) : IEvent
{
    public static string Name => "order.confirmed";
}

/// <summary>The saga ended without an order: no stock or payment failed. Any held stock has been released.</summary>
public sealed record OrderCancelled(Guid OrderId, string Reason) : IEvent
{
    public static string Name => "order.cancelled";
}
