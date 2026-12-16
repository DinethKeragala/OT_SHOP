using Microsoft.Extensions.Options;
using OrderService.Application;

namespace OrderService.Infrastructure;

/// <summary>Periodically cancels orders that waited too long for stock or payment (ADR-0010).</summary>
internal sealed class OrderTimeoutJob(
    IServiceScopeFactory scopes,
    IOptions<SagaOptions> options,
    TimeProvider clock,
    ILogger<OrderTimeoutJob> logger) : BackgroundService
{
    private const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var cancelled = await scope.ServiceProvider.GetRequiredService<OrderSaga>().TimeOutDueAsync(BatchSize, stoppingToken);
                if (cancelled > 0)
                    logger.LogInformation("Cancelled {Count} timed-out order(s).", cancelled);
                if (cancelled == BatchSize) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Order timeout check failed; it will run again.");
            }

            try { await Task.Delay(options.Value.TimeoutCheckInterval, clock, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
