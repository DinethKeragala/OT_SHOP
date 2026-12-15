using System.ComponentModel.DataAnnotations;
using ProductService.Domain;

namespace ProductService.Application;

public sealed record CreateProductRequest(
    [Required, StringLength(Product.SkuMaxLength)] string Sku,
    [Required, StringLength(Product.NameMaxLength)] string Name,
    [StringLength(Product.DescriptionMaxLength)] string? Description,
    [Range(typeof(decimal), "0.01", "9999999999999999.99")] decimal Price,
    [StringLength(3, MinimumLength = 3)] string? Currency);

public sealed record UpdateProductRequest(
    [Required, StringLength(Product.NameMaxLength)] string Name,
    [StringLength(Product.DescriptionMaxLength)] string? Description);

public sealed record ChangePriceRequest(
    [Range(typeof(decimal), "0.01", "9999999999999999.99")] decimal Price,
    [StringLength(3, MinimumLength = 3)] string? Currency);

public sealed record ProductResponse(
    Guid Id,
    string Sku,
    string Name,
    string? Description,
    decimal Price,
    string Currency,
    bool IsActive,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    public static ProductResponse From(Product p) =>
        new(p.Id, p.Sku, p.Name, p.Description, p.Price, p.Currency, p.IsActive, p.CreatedAt, p.UpdatedAt);
}

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record ProductQuery(int Page = 1, int PageSize = 20, string? Search = null, bool IncludeInactive = false)
{
    public const int MaxPageSize = 100;
}
