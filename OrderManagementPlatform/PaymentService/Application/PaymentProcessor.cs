using Contracts.Payment;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using PaymentService.Domain;
using PaymentService.Infrastructure;

namespace PaymentService.Application;

public sealed record PaymentResponse(
    Guid Id, Guid OrderId, decimal Amount, string Currency, string Status, string? FailureReason, DateTime CreatedAt)
{
    public static PaymentResponse From(Payment p) =>
        new(p.Id, p.OrderId, p.Amount, p.Currency, p.Status.ToString(), p.FailureReason, p.CreatedAt);
}

/// <summary>
/// Handles payment.process: charge once per order and reply payment.completed or payment.failed through the outbox,
/// in the same transaction as the stored payment. Works on the DbContext directly (ADR-0002).
/// </summary>
public sealed class PaymentProcessor(PaymentDbContext db, IPaymentGateway gateway, TimeProvider clock, ILogger<PaymentProcessor> logger)
{
    public async Task ProcessAsync(ProcessPayment command, CancellationToken ct)
    {
        var existing = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.OrderId == command.OrderId, ct);
        if (existing is not null)
        {
            // Redelivered or re-sent command: never charge twice, just answer again.
            logger.LogInformation("Order {OrderId} already has payment {PaymentId} ({Status}); replying again.",
                command.OrderId, existing.Id, existing.Status);
            AddReply(existing);
            await db.SaveChangesAsync(ct);
            return;
        }

        var invalid = Validate(command);
        var result = invalid is null
            ? await gateway.ChargeAsync(command.OrderId, command.Amount, command.Currency, ct)
            : ChargeResult.Declined(invalid);

        var now = clock.GetUtcNow().UtcDateTime;
        var payment = result.Succeeded
            ? Payment.Completed(command.OrderId, command.Amount, command.Currency, now)
            : Payment.Failed(command.OrderId, command.Amount, command.Currency, result.DeclineReason!, now);

        db.Payments.Add(payment);
        AddReply(payment);
        // A concurrent duplicate hits the unique order_id index here; the consumer retries and takes the path above.
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Payment {PaymentId} for order {OrderId}: {Status} {Amount} {Currency}.",
            payment.Id, payment.OrderId, payment.Status, payment.Amount, payment.Currency);
    }

    public async Task<PaymentResponse?> GetByOrderAsync(Guid orderId, CancellationToken ct)
    {
        var payment = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.OrderId == orderId, ct);
        return payment is null ? null : PaymentResponse.From(payment);
    }

    /// <summary>An invalid command is answered with payment.failed, so the order is cancelled instead of waiting.</summary>
    private static string? Validate(ProcessPayment command)
    {
        if (command.Amount <= 0) return "Invalid amount.";
        if (command.Currency is not { Length: 3 }) return "Invalid currency.";
        return null;
    }

    private void AddReply(Payment payment)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (payment.Status == PaymentStatus.Completed)
            db.AddToOutbox(new PaymentCompleted(payment.OrderId, payment.Id), now);
        else
            db.AddToOutbox(new PaymentFailed(payment.OrderId, payment.FailureReason!), now);
    }
}
