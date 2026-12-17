using Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NotificationService.Application;

namespace NotificationService.Controllers;

/// <summary>For staff: what was sent for an order, and why sending failed. Emails are only sent from events.</summary>
[ApiController]
[Route("api/notifications")]
[Authorize(Roles = Roles.Admin)]
[Produces("application/json")]
public sealed class NotificationsController(NotificationDispatcher notifications) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<NotificationResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ListForOrder([FromQuery] Guid? orderId, CancellationToken ct) =>
        orderId is { } id && id != Guid.Empty
            ? Ok(await notifications.ListForOrderAsync(id, ct))
            : Problem(statusCode: StatusCodes.Status400BadRequest, title: "The orderId query parameter is required.");
}
