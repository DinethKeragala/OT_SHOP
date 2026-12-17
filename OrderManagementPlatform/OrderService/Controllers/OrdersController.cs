using Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderService.Application;
using OrderService.Domain;

namespace OrderService.Controllers;

/// <summary>Signed-in users place and read their own orders; admins can read every order (ADR-0013).</summary>
[ApiController]
[Route("api/orders")]
[Authorize]
[Produces("application/json")]
public sealed class OrdersController(OrderPlacementService orders) : ControllerBase
{
    /// <summary>
    /// Places an order for the caller. Returns 202 Accepted: the order starts as AwaitingStock and the saga finishes it
    /// asynchronously (Confirmed or Cancelled). Poll the Location URL for the outcome.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Place(PlaceOrderRequest request, CancellationToken ct)
    {
        var customer = new OrderCustomer(User.GetUserId(), User.GetEmail() ?? "");
        var order = await orders.PlaceAsync(request, customer, ct);
        return AcceptedAtAction(nameof(Get), new { id = order.Id }, order);
    }

    /// <summary>404 if the order does not exist or is not the caller's.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        await orders.GetAsync(id, Reader, ct) is { } order ? Ok(order) : NotFound();

    /// <summary>Newest first. Optional <c>status</c>: AwaitingStock, AwaitingPayment, Confirmed, Cancelled.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResponse<OrderResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<PagedResponse<OrderResponse>> List([FromQuery] OrderQuery query, CancellationToken ct) =>
        await orders.ListAsync(query, Reader, ct);

    private OrderReader Reader => new(User.GetUserId(), User.IsAdmin());
}
