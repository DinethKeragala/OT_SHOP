using InventoryService.Application;
using Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InventoryService.Controllers;

[ApiController]
[Route("api/inventory/items")]
[Authorize(Roles = Roles.Admin)] // staff only; the saga uses RabbitMQ, not this API (ADR-0013)
[Produces("application/json")]
public sealed class StockItemsController(StockService stock) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<StockItemResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreateStockItemRequest request, CancellationToken ct)
    {
        var item = await stock.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { productId = item.ProductId }, item);
    }

    [HttpGet("{productId:guid}")]
    [ProducesResponseType<StockItemResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid productId, CancellationToken ct) =>
        await stock.GetAsync(productId, ct) is { } item ? Ok(item) : NotFound();

    /// <summary>Stock for several products: <c>?productIds=a&amp;productIds=b</c>. Unknown products are left out.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<StockItemResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IReadOnlyList<StockItemResponse>> GetMany([FromQuery] Guid[] productIds, CancellationToken ct) =>
        await stock.GetManyAsync(productIds, ct);

    [HttpPost("{productId:guid}/adjustments")]
    [ProducesResponseType<StockItemResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Adjust(Guid productId, AdjustStockRequest request, CancellationToken ct) =>
        await stock.AdjustAsync(productId, request, ct) is { } item ? Ok(item) : NotFound();
}
