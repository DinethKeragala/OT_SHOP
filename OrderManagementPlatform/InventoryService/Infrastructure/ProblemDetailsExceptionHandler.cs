using InventoryService.Application;
using InventoryService.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InventoryService.Infrastructure;

/// <summary>Turns known business exceptions into RFC 7807 responses. Anything else falls through to a 500.</summary>
internal sealed class ProblemDetailsExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var problem = exception switch
        {
            DomainException e => Problem(StatusCodes.Status400BadRequest, "Invalid request", e.Message),
            InsufficientStockException e => WithShortfalls(
                Problem(StatusCodes.Status409Conflict, "Insufficient stock", e.Message), e.Shortfalls),
            ReservationStateException e => Problem(StatusCodes.Status409Conflict, "Invalid reservation state", e.Message),
            ConflictException e => Problem(StatusCodes.Status409Conflict, "Conflict", e.Message),
            DbUpdateConcurrencyException => Problem(StatusCodes.Status409Conflict, "Concurrent update",
                "The stock was changed by other requests too many times in a row. Try again."),
            _ => null,
        };
        if (problem is null) return false;

        context.Response.StatusCode = problem.Status!.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = problem,
        });
    }

    private static ProblemDetails Problem(int status, string title, string detail) =>
        new() { Status = status, Title = title, Detail = detail };

    private static ProblemDetails WithShortfalls(ProblemDetails problem, IReadOnlyList<StockShortfall> shortfalls)
    {
        problem.Extensions["shortfalls"] = shortfalls;
        return problem;
    }
}
