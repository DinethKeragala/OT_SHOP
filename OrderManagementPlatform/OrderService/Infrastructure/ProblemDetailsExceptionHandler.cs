using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using OrderService.Application;
using OrderService.Domain;

namespace OrderService.Infrastructure;

/// <summary>Turns known business exceptions into RFC 7807 responses. Anything else falls through to a 500.</summary>
internal sealed class ProblemDetailsExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        (int status, string title)? mapped = exception switch
        {
            DomainException => (StatusCodes.Status400BadRequest, "Invalid order"),
            ProductCatalogUnavailableException => (StatusCodes.Status503ServiceUnavailable, "Product catalogue unavailable"),
            _ => null,
        };
        if (mapped is null) return false;

        context.Response.StatusCode = mapped.Value.status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = mapped.Value.status,
                Title = mapped.Value.title,
                Detail = exception.Message,
            },
        });
    }
}
