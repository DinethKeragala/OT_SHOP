namespace ProductService.Domain;

/// <summary>Thrown when an operation would break a product business rule.</summary>
public sealed class DomainException(string message) : Exception(message);
