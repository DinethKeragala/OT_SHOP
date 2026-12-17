using CartService.Application;
using CartService.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CartService.Infrastructure;

/// <summary>Turns known exceptions into RFC 7807 responses. Anything else falls through to a 500.</summary>
internal sealed class ProblemDetailsExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is OrderRejectedException rejected)
        {
            // OrderService's own answer (for example an inactive product), passed on as it was.
            context.Response.StatusCode = rejected.StatusCode;
            context.Response.ContentType = rejected.ContentType ?? "application/problem+json";
            await context.Response.WriteAsync(rejected.Body, ct);
            return true;
        }

        (int status, string title)? mapped = exception switch
        {
            DomainException => (StatusCodes.Status400BadRequest, "Invalid cart request"),
            ProductCatalogUnavailableException => (StatusCodes.Status503ServiceUnavailable, "Product catalogue unavailable"),
            OrderServiceUnavailableException => (StatusCodes.Status503ServiceUnavailable, "Order service unavailable"),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "The cart was changed by another request. Try again."),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
                => (StatusCodes.Status409Conflict, "The cart was changed by another request. Try again."),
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
                Detail = exception is DbUpdateException ? null : exception.Message,
            },
        });
    }
}
