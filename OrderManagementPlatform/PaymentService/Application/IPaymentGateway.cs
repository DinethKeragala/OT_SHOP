namespace PaymentService.Application;

/// <summary>Result of asking the payment provider to charge an amount.</summary>
public sealed record ChargeResult(bool Succeeded, string? DeclineReason)
{
    public static ChargeResult Approved() => new(true, null);
    public static ChargeResult Declined(string reason) => new(false, reason);
}

/// <summary>
/// The payment provider. Today only <c>MockPaymentGateway</c> exists (ADR-0011); a real provider (Stripe, Adyen, …)
/// would be a second implementation, with no change to the rest of the service.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>Charges the amount. A decline is a normal result; an exception means "try again later".</summary>
    Task<ChargeResult> ChargeAsync(Guid orderId, decimal amount, string currency, CancellationToken ct);
}
