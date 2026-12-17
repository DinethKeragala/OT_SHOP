using System.ComponentModel.DataAnnotations;
using OrderService.Domain;

namespace OrderService.Application;

public sealed record PlaceOrderLineRequest(
    Guid ProductId,
    [Range(1, Order.MaxQuantityPerLine)] int Quantity);

public sealed record PlaceOrderRequest(
    [Required, MinLength(1), MaxLength(Order.MaxLines)] IReadOnlyList<PlaceOrderLineRequest> Lines);

public sealed record OrderLineResponse(
    Guid ProductId, string Sku, string ProductName, decimal UnitPrice, int Quantity, decimal LineTotal);

public sealed record OrderResponse(
    Guid Id,
    Guid CustomerId,
    string CustomerEmail,
    string Status,
    IReadOnlyList<OrderLineResponse> Lines,
    decimal Total,
    string Currency,
    string? CancellationReason,
    Guid? PaymentId,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    public static OrderResponse From(Order o) =>
        new(o.Id, o.CustomerId, o.CustomerEmail, o.Status.ToString(),
            o.Lines.Select(l => new OrderLineResponse(l.ProductId, l.Sku, l.ProductName, l.UnitPrice, l.Quantity, l.LineTotal)).ToList(),
            o.Total, o.Currency, o.CancellationReason, o.PaymentId, o.CreatedAt, o.UpdatedAt);
}

/// <summary>Who is asking. Customers see only their own orders; admins see all of them.</summary>
public sealed record OrderReader(Guid UserId, bool IsAdmin)
{
    public bool CanRead(Order order) => IsAdmin || order.CustomerId == UserId;
}

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record OrderQuery(int Page = 1, int PageSize = 20, OrderStatus? Status = null)
{
    public const int MaxPageSize = 100;
}

/// <summary>Saga timings (ADR-0010), bound from the <c>Saga</c> section.</summary>
public sealed class SagaOptions
{
    public const string SectionName = "Saga";

    /// <summary>How long to wait for InventoryService's answer. Must be shorter than InventoryService's hold time.</summary>
    public TimeSpan StockTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How long to wait for PaymentService's answer. Must be shorter than InventoryService's hold time.</summary>
    public TimeSpan PaymentTimeout { get; set; } = TimeSpan.FromMinutes(10);

    public TimeSpan TimeoutCheckInterval { get; set; } = TimeSpan.FromSeconds(30);
}
