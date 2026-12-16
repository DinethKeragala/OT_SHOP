namespace PaymentService.Domain;

public enum PaymentStatus
{
    Completed,
    Failed,
}

/// <summary>
/// The outcome of charging one order. There is at most one payment per order, so a repeated
/// payment.process command gets the stored answer instead of a second charge.
/// </summary>
public sealed class Payment
{
    public const int ReasonMaxLength = 500;

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = null!;
    public PaymentStatus Status { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private Payment() { } // EF Core

    public static Payment Completed(Guid orderId, decimal amount, string currency, DateTime utcNow) =>
        new()
        {
            Id = Guid.CreateVersion7(utcNow),
            OrderId = orderId,
            Amount = amount,
            Currency = currency,
            Status = PaymentStatus.Completed,
            CreatedAt = utcNow,
        };

    public static Payment Failed(Guid orderId, decimal amount, string currency, string reason, DateTime utcNow) =>
        new()
        {
            Id = Guid.CreateVersion7(utcNow),
            OrderId = orderId,
            Amount = amount,
            Currency = currency ?? "",
            Status = PaymentStatus.Failed,
            FailureReason = reason.Length > ReasonMaxLength ? reason[..ReasonMaxLength] : reason,
            CreatedAt = utcNow,
        };
}
