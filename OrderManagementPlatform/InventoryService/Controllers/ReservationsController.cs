using InventoryService.Application;
using Microsoft.AspNetCore.Mvc;

namespace InventoryService.Controllers;

[ApiController]
[Route("api/inventory/reservations")]
[Produces("application/json")]
public sealed class ReservationsController(ReservationService reservations) : ControllerBase
{
    /// <summary>Reserves stock for an order, all lines or none. Repeating the same request returns 200 with the existing reservation.</summary>
    [HttpPost]
    [ProducesResponseType<ReservationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ReservationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reserve(ReserveStockRequest request, CancellationToken ct)
    {
        var result = await reservations.ReserveAsync(request, ct);
        return result.Created
            ? CreatedAtAction(nameof(Get), new { orderId = result.Reservation.OrderId }, result.Reservation)
            : Ok(result.Reservation);
    }

    [HttpGet("{orderId:guid}")]
    [ProducesResponseType<ReservationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid orderId, CancellationToken ct) =>
        await reservations.GetAsync(orderId, ct) is { } reservation ? Ok(reservation) : NotFound();

    [HttpPost("{orderId:guid}/commit")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Commit(Guid orderId, CancellationToken ct) =>
        await reservations.CommitAsync(orderId, ct) ? NoContent() : NotFound();

    [HttpPost("{orderId:guid}/release")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Release(Guid orderId, CancellationToken ct) =>
        await reservations.ReleaseAsync(orderId, ct) ? NoContent() : NotFound();
}
