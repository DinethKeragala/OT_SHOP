using Contracts.Payment;
using Messaging.Consuming;
using PaymentService.Application;

namespace PaymentService.Consumers;

/// <summary>payment.process → charge (mock) and reply through the outbox.</summary>
public sealed class ProcessPaymentHandler(PaymentProcessor payments) : IMessageHandler<ProcessPayment>
{
    public Task HandleAsync(ProcessPayment message, MessageContext context, CancellationToken ct) =>
        payments.ProcessAsync(message, ct);
}
