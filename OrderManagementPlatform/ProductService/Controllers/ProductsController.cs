using Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProductService.Application;

namespace ProductService.Controllers;

[ApiController]
[Route("api/products")]
/// <summary>Anyone can read the catalogue; only admins change it (ADR-0013).</summary>
[Authorize(Roles = Roles.Admin)]
[Produces("application/json")]
public sealed class ProductsController(ProductCatalogService catalog) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreateProductRequest request, CancellationToken ct)
    {
        var product = await catalog.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = product.Id }, product);
    }

    [AllowAnonymous]
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct) =>
        OkOrNotFound(await catalog.GetByIdAsync(id, ct));

    [AllowAnonymous]
    [HttpGet("by-sku/{sku}")]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBySku(string sku, CancellationToken ct) =>
        OkOrNotFound(await catalog.GetBySkuAsync(sku, ct));

    [AllowAnonymous]
    [HttpGet]
    [ProducesResponseType<PagedResponse<ProductResponse>>(StatusCodes.Status200OK)]
    public async Task<PagedResponse<ProductResponse>> List([FromQuery] ProductQuery query, CancellationToken ct) =>
        await catalog.ListAsync(query, ct);

    [HttpPut("{id:guid}")]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateDetails(Guid id, UpdateProductRequest request, CancellationToken ct) =>
        OkOrNotFound(await catalog.UpdateDetailsAsync(id, request, ct));

    [HttpPut("{id:guid}/price")]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ChangePrice(Guid id, ChangePriceRequest request, CancellationToken ct) =>
        OkOrNotFound(await catalog.ChangePriceAsync(id, request, ct));

    [HttpPost("{id:guid}/deactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct) =>
        await catalog.DeactivateAsync(id, ct) is null ? NotFound() : NoContent();

    [HttpPost("{id:guid}/activate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Activate(Guid id, CancellationToken ct) =>
        await catalog.ActivateAsync(id, ct) is null ? NotFound() : NoContent();

    private IActionResult OkOrNotFound(ProductResponse? product) => product is null ? NotFound() : Ok(product);
}
