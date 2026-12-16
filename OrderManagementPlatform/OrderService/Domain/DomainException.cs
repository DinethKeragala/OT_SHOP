namespace OrderService.Domain;

/// <summary>Thrown when an operation would break an order business rule.</summary>
public sealed class DomainException(string message) : Exception(message);
