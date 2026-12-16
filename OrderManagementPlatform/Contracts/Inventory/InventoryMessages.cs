using Contracts.Messaging;

namespace Contracts.Inventory;

/// <summary>One product line of an order.</summary>
public sealed record OrderLine(Guid ProductId, int Quantity);

/// <summary>A product line that could not be reserved.</summary>
public sealed record StockShortfall(Guid ProductId, int Requested, int Available);

// ---- Commands (OrderService -> InventoryService) ----

/// <summary>Hold stock for every line of the order, or none. Replies: <see cref="InventoryReserved"/> or <see cref="InventoryReservationFailed"/>.</summary>
public sealed record ReserveInventory(Guid OrderId, IReadOnlyList<OrderLine> Lines) : ICommand
{
    public static string Name => "inventory.reserve";
}

/// <summary>The order is confirmed: the held units leave stock. No reply.</summary>
public sealed record CommitInventory(Guid OrderId) : ICommand
{
    public static string Name => "inventory.commit";
}

/// <summary>The order is cancelled (compensation): the held units become available again. No reply.</summary>
public sealed record ReleaseInventory(Guid OrderId, string Reason) : ICommand
{
    public static string Name => "inventory.release";
}

// ---- Events (InventoryService -> subscribers, mainly OrderService) ----

/// <summary>Every line of the order is held until <paramref name="ExpiresAt"/>.</summary>
public sealed record InventoryReserved(Guid OrderId, DateTimeOffset ExpiresAt) : IEvent
{
    public static string Name => "inventory.reserved";
}

/// <summary>At least one line had too little stock; nothing was held. Shortfalls may be empty for a repeated request.</summary>
public sealed record InventoryReservationFailed(Guid OrderId, IReadOnlyList<StockShortfall> Shortfalls) : IEvent
{
    public static string Name => "inventory.reservation-failed";
}

/// <summary>
/// A pending reservation passed its expiry time and was released by InventoryService's expiry job (safety net for
/// orders that never finished). The stock is available again; a later <see cref="CommitInventory"/> for it fails.
/// </summary>
public sealed record InventoryReservationExpired(Guid OrderId) : IEvent
{
    public static string Name => "inventory.reservation-expired";
}
