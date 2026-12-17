using System.ComponentModel.DataAnnotations;
using CartService.Domain;

namespace CartService.Application;

public sealed record AddItemRequest(Guid ProductId, [Range(1, Cart.MaxQuantityPerLine)] int Quantity);

/// <summary>Zero removes the product.</summary>
public sealed record SetQuantityRequest([Range(0, Cart.MaxQuantityPerLine)] int Quantity);

/// <summary>
/// A cart line with the product as ProductService has it now. Product fields are null when ProductService could not
/// be reached; <c>available</c> is false when the product no longer exists or is no longer sold.
/// </summary>
public sealed record CartLineResponse(
    Guid ProductId,
    int Quantity,
    string? Sku,
    string? Name,
    decimal? UnitPrice,
    string? Currency,
    decimal? LineTotal,
    bool Available);

/// <summary>
/// The caller's cart. Prices are for display only: OrderService prices the order again at checkout (ADR-0009).
/// <c>total</c> is null when product details are missing or the products use different currencies.
/// </summary>
public sealed record CartResponse(
    IReadOnlyList<CartLineResponse> Lines,
    int ItemCount,
    decimal? Total,
    string? Currency,
    bool ProductDetailsAvailable,
    DateTime? UpdatedAt);
