using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace InventoryService.Application;

/// <summary>
/// Reruns a read-change-save operation when it loses a race on the database (see ADR-0005).
/// Every attempt must load its data again; the change tracker is cleared between attempts.
/// </summary>
internal static class ConcurrencyRetry
{
    public const int MaxAttempts = 5;

    public static async Task<T> RetryOnConflictAsync<T>(this DbContext db, Func<Task<T>> operation, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await operation();
            }
            catch (DbUpdateException ex) when (attempt < MaxAttempts && IsRetryable(ex))
            {
                db.ChangeTracker.Clear();
                // Small random back-off so the racing requests don't collide again in lockstep.
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * attempt), ct);
            }
        }
    }

    // xmin mismatch: another request changed the row after we read it.
    // Unique violation: a concurrent request inserted the same stock item or order; the retry finds it.
    // Deadlock / serialization failure: PostgreSQL aborted the transaction; it is safe to run again.
    private static bool IsRetryable(DbUpdateException ex) =>
        ex is DbUpdateConcurrencyException ||
        ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure
        };
}
