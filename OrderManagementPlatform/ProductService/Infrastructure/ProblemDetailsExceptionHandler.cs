using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductService.Application;
using ProductService.Domain;

namespace ProductService.Infrastructure;

/// <summary>Turns known business exceptions into RFC 7807 responses. Anything else falls through to a 500.</summary>
internal sealed class ProblemDetailsExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        (int status, string title, string detail)? mapped = exception switch
        {
            DomainException e => (StatusCodes.Status400BadRequest, "Invalid product", e.Message),
            ConflictException e => (StatusCodes.Status409Conflict, "Conflict", e.Message),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "Concurrent update",
                "The product was changed by another request. Reload it and try again."),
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
                Detail = mapped.Value.detail,
            },
        });
    }
}
