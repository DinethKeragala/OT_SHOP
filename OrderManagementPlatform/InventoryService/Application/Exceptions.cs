using InventoryService.Domain;

namespace InventoryService.Application;

/// <summary>Thrown when a request conflicts with the current state (for example, a stock item that already exists).</summary>
public sealed class ConflictException(string message) : Exception(message);

/// <summary>Thrown when a reservation is rejected because at least one line has too little stock.</summary>
public sealed class InsufficientStockException(string message, IReadOnlyList<StockShortfall> shortfalls) : Exception(message)
{
    public IReadOnlyList<StockShortfall> Shortfalls { get; } = shortfalls;
}
