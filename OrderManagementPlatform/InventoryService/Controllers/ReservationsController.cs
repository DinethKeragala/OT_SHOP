using InventoryService.Application;
using Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InventoryService.Controllers;

[ApiController]
[Route("api/inventory/reservations")]
[Authorize(Roles = Roles.Admin)] // staff only; the saga uses RabbitMQ, not this API (ADR-0013)
[Produces("application/json")]
public sealed class ReservationsController(ReservationService reservations) : ControllerBase
{
    /// <summary>
    /// Reserves stock for an order, all lines or none. Repeating the same request returns 200 with the existing
    /// reservation. Not enough stock: 409 with the short lines. Also sends the saga reply (inventory.reserved / .reservation-failed).
    /// </summary>
    [HttpPost]
    [ProducesResponseType<ReservationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ReservationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reserve(ReserveStockRequest request, CancellationToken ct)
    {
        var result = await reservations.ReserveAsync(request, ct);
        if (result.IsRejected) return InsufficientStock(result);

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

    private ObjectResult InsufficientStock(ReserveResult result)
    {
        var orderId = result.Reservation.OrderId;
        var detail = result.Created
            ? $"Not enough stock to reserve order {orderId}. Nothing was reserved."
            : $"The reservation for order {orderId} was rejected earlier for insufficient stock.";

        var problem = ProblemDetailsFactory.CreateProblemDetails(
            HttpContext, StatusCodes.Status409Conflict, "Insufficient stock", detail: detail);
        problem.Extensions["shortfalls"] = result.Shortfalls;
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
    }
}
