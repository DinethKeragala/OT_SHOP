using Contracts.Messaging;

namespace Messaging.Consuming;

/// <summary>
/// Handles one message type. Runs in its own DI scope. The message is acknowledged only after this returns, so do
/// the work and add any outgoing messages to the outbox in one <c>SaveChanges</c>.
/// Must be idempotent: the same message can arrive more than once.
/// Throw <see cref="PoisonMessageException"/> when retrying cannot help; any other exception is retried.
/// </summary>
public interface IMessageHandler<in TMessage> where TMessage : IMessage
{
    Task HandleAsync(TMessage message, MessageContext context, CancellationToken ct);
}

/// <param name="MessageId">AMQP <c>message_id</c>: the same for every copy and retry of one message.</param>
/// <param name="CorrelationId">AMQP <c>correlation_id</c>: the order id.</param>
/// <param name="Attempt">1 on the first delivery, then 2, 3, … after retries.</param>
public sealed record MessageContext(Guid MessageId, Guid CorrelationId, int Attempt);

/// <summary>The message can never be processed (invalid content, impossible state). It goes straight to the dead-letter queue.</summary>
public sealed class PoisonMessageException(string message, Exception? inner = null) : Exception(message, inner);
