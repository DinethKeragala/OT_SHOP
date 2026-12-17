using System.Text.Json;

namespace CartService.Application;

/// <summary>The order OrderService accepted: its id and its JSON exactly as OrderService returned it.</summary>
public sealed record PlacedOrder(Guid OrderId, JsonElement Order);

/// <summary>Places orders in OrderService on the customer's behalf (ADR-0014).</summary>
public interface IOrderPlacement
{
    /// <param name="authorization">The caller's <c>Authorization</c> header, passed on so the order is theirs.</param>
    /// <exception cref="OrderRejectedException">OrderService refused the order (4xx).</exception>
    /// <exception cref="OrderServiceUnavailableException">OrderService failed or could not be reached; the order may or may not exist.</exception>
    Task<PlacedOrder> PlaceAsync(IReadOnlyList<(Guid ProductId, int Quantity)> lines, string authorization, CancellationToken ct);
}

/// <summary>OrderService answered 4xx. Its problem details are passed back to the client unchanged.</summary>
public sealed class OrderRejectedException(int statusCode, string body, string? contentType)
    : Exception($"OrderService refused the order ({statusCode}).")
{
    public int StatusCode { get; } = statusCode;
    public string Body { get; } = body;
    public string? ContentType { get; } = contentType;
}

public sealed class OrderServiceUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
