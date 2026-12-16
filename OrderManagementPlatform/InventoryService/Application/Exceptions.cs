namespace InventoryService.Application;

/// <summary>Thrown when a request conflicts with the current state (for example, a stock item that already exists).</summary>
public sealed class ConflictException(string message) : Exception(message);
