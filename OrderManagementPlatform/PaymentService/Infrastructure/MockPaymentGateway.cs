using Microsoft.Extensions.Options;
using PaymentService.Application;

namespace PaymentService.Infrastructure;

public sealed class MockPaymentGatewayOptions
{
    public const string SectionName = "MockPaymentGateway";

    /// <summary>Amounts above this are declined, so the failure path can be triggered with a large order.</summary>
    public decimal DeclineAmountsAbove { get; set; } = 1000m;

    /// <summary>Pretend processing time, so the AwaitingPayment state can be observed.</summary>
    public TimeSpan ProcessingDelay { get; set; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Stands in for a real payment provider (ADR-0011). Deterministic: approves amounts up to
/// <see cref="MockPaymentGatewayOptions.DeclineAmountsAbove"/> and declines anything larger. No money moves.
/// </summary>
public sealed class MockPaymentGateway(IOptions<MockPaymentGatewayOptions> options, TimeProvider clock) : IPaymentGateway
{
    public async Task<ChargeResult> ChargeAsync(Guid orderId, decimal amount, string currency, CancellationToken ct)
    {
        var settings = options.Value;
        if (settings.ProcessingDelay > TimeSpan.Zero)
            await Task.Delay(settings.ProcessingDelay, clock, ct);

        return amount > settings.DeclineAmountsAbove
            ? ChargeResult.Declined($"Card declined (mock: amounts above {settings.DeclineAmountsAbove:0.00} {currency} are declined).")
            : ChargeResult.Approved();
    }
}
