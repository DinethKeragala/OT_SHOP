using Authentication;
using CartService.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CartService.Controllers;

/// <summary>The signed-in user's own cart. There is no way to read another user's cart.</summary>
[ApiController]
[Route("api/cart")]
[Authorize]
[Produces("application/json")]
public sealed class CartController(ShoppingCartService carts, CheckoutService checkout) : ControllerBase
{
    /// <summary>The cart with current names and prices. An empty cart if nothing was added yet.</summary>
    [HttpGet]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    public Task<CartResponse> Get(CancellationToken ct) => carts.GetAsync(Caller, ct);

    /// <summary>Adds units of a product; a product already in the cart gets them added to its line.</summary>
    [HttpPost("items")]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public Task<CartResponse> Add(AddItemRequest request, CancellationToken ct) => carts.AddAsync(Caller, request, ct);

    /// <summary>Sets the quantity of a product. Zero removes it.</summary>
    [HttpPut("items/{productId:guid}")]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public Task<CartResponse> SetQuantity(Guid productId, SetQuantityRequest request, CancellationToken ct) =>
        carts.SetQuantityAsync(Caller, productId, request.Quantity, ct);

    [HttpDelete("items/{productId:guid}")]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Remove(Guid productId, CancellationToken ct) =>
        await carts.RemoveAsync(Caller, productId, ct) is { } cart ? Ok(cart) : NotFound();

    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Clear(CancellationToken ct)
    {
        await carts.ClearAsync(Caller, ct);
        return NoContent();
    }

    /// <summary>
    /// Places an order for everything in the cart (ADR-0014). 202 with the order from OrderService; follow Location
    /// for its outcome. The ordered items leave the cart only when OrderService accepts the order.
    /// </summary>
    [HttpPost("checkout")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Checkout(CancellationToken ct)
    {
        var placed = await checkout.CheckoutAsync(Caller, Request.Headers.Authorization.ToString(), ct);
        // Relative to the gateway, which routes /api/orders to OrderService.
        return Accepted($"/api/orders/{placed.OrderId}", placed.Order);
    }

    private Guid Caller => User.GetUserId();
}
