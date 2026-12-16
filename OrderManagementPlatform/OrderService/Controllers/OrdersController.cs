using Microsoft.AspNetCore.Mvc;
using OrderService.Application;

namespace OrderService.Controllers;

[ApiController]
[Route("api/orders")]
[Produces("application/json")]
public sealed class OrdersController(OrderPlacementService orders) : ControllerBase
{
    /// <summary>
    /// Places an order. Returns 202 Accepted: the order starts as AwaitingStock and the saga finishes it
    /// asynchronously (Confirmed or Cancelled). Poll the Location URL for the outcome.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Place(PlaceOrderRequest request, CancellationToken ct)
    {
        var order = await orders.PlaceAsync(request, ct);
        return AcceptedAtAction(nameof(Get), new { id = order.Id }, order);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        await orders.GetAsync(id, ct) is { } order ? Ok(order) : NotFound();

    /// <summary>Newest first. Optional <c>status</c>: AwaitingStock, AwaitingPayment, Confirmed, Cancelled.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResponse<OrderResponse>>(StatusCodes.Status200OK)]
    public async Task<PagedResponse<OrderResponse>> List([FromQuery] OrderQuery query, CancellationToken ct) =>
        await orders.ListAsync(query, ct);
}
