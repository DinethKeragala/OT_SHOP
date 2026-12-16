using Contracts.Messaging;

namespace Contracts.Payment;

// ---- Commands (OrderService -> PaymentService) ----

/// <summary>Charge the order total. Replies: <see cref="PaymentCompleted"/> or <see cref="PaymentFailed"/>.</summary>
/// <param name="Amount">Order total, at most 2 decimals; prices were copied onto the order when it was placed.</param>
/// <param name="Currency">ISO 4217 code, for example <c>USD</c>.</param>
public sealed record ProcessPayment(Guid OrderId, decimal Amount, string Currency) : ICommand
{
    public static string Name => "payment.process";
}

// ---- Events (PaymentService -> subscribers, mainly OrderService) ----

public sealed record PaymentCompleted(Guid OrderId, Guid PaymentId) : IEvent
{
    public static string Name => "payment.completed";
}

public sealed record PaymentFailed(Guid OrderId, string Reason) : IEvent
{
    public static string Name => "payment.failed";
}
