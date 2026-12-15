namespace ProductService.Application;

/// <summary>Thrown when a request conflicts with the current state (for example, a duplicate SKU).</summary>
public sealed class ConflictException(string message) : Exception(message);
