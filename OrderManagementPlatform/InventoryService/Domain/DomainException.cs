namespace InventoryService.Domain;

/// <summary>Thrown when an operation would break a stock or reservation business rule.</summary>
public sealed class DomainException(string message) : Exception(message);

/// <summary>Thrown when a reservation cannot move to the requested status (for example, releasing a committed reservation).</summary>
public sealed class ReservationStateException(string message) : Exception(message);
