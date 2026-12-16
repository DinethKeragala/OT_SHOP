using InventoryService.Application;
using Microsoft.Extensions.Options;

namespace InventoryService.Infrastructure;

/// <summary>
/// Periodically releases pending reservations past their expiry time (ADR-0010). A safety net: normally OrderService
/// commits or releases long before, because its own timeouts are shorter than the hold time.
/// </summary>
internal sealed class ReservationExpiryJob(
    IServiceScopeFactory scopes,
    IOptions<ReservationOptions> options,
    TimeProvider clock,
    ILogger<ReservationExpiryJob> logger) : BackgroundService
{
    private const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var expired = await scope.ServiceProvider.GetRequiredService<ReservationService>()
                    .ExpireDueAsync(BatchSize, stoppingToken);
                if (expired > 0)
                    logger.LogInformation("Released {Count} expired reservation(s).", expired);
                if (expired == BatchSize) continue; // more may be due
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Reservation expiry check failed; it will run again.");
            }

            try { await Task.Delay(options.Value.ExpiryCheckInterval, clock, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
