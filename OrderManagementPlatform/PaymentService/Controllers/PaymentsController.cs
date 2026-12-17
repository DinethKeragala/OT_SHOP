using Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PaymentService.Application;

namespace PaymentService.Controllers;

/// <summary>Read-only view of payments, for checking what the mock decided. Payments are made only through payment.process.</summary>
[ApiController]
[Route("api/payments")]
[Authorize(Roles = Roles.Admin)] // staff only; the saga uses RabbitMQ, not this API (ADR-0013)
[Produces("application/json")]
public sealed class PaymentsController(PaymentProcessor payments) : ControllerBase
{
    [HttpGet("by-order/{orderId:guid}")]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetByOrder(Guid orderId, CancellationToken ct) =>
        await payments.GetByOrderAsync(orderId, ct) is { } payment ? Ok(payment) : NotFound();
}
