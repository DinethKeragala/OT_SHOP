namespace CartService.Domain;

/// <summary>Thrown when an operation would break a cart rule.</summary>
public sealed class DomainException(string message) : Exception(message);
