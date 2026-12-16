using System.Text;
using Contracts.Messaging;

namespace Messaging.Outbox;

/// <summary>
/// A message waiting to be published. It is saved in the same database transaction as the business change that
/// produced it, so the change and the message are stored together or not at all (transactional outbox).
/// </summary>
public sealed class OutboxMessage
{
    public const int MaxErrorLength = 2000;

    /// <summary>Also the AMQP <c>message_id</c>; consumers use it to recognise duplicates.</summary>
    public Guid Id { get; private set; }

    public string Exchange { get; private set; } = null!;

    /// <summary>The message name; also its routing key and AMQP <c>type</c>.</summary>
    public string Name { get; private set; } = null!;

    /// <summary>The message body as JSON.</summary>
    public string Payload { get; private set; } = null!;

    public Guid CorrelationId { get; private set; }
    public DateTime OccurredAt { get; private set; }
    public DateTime? SentAt { get; private set; }
    public int Attempts { get; private set; }
    public DateTime? NextAttemptAt { get; private set; }
    public string? LastError { get; private set; }

    private OutboxMessage() { } // EF Core

    public static OutboxMessage Create<T>(T message, DateTime utcNow) where T : IMessage => new()
    {
        // Version 7 Guids sort by creation time, which keeps the outbox roughly in insertion order.
        Id = Guid.CreateVersion7(utcNow),
        Exchange = Exchanges.For<T>(),
        Name = T.Name,
        Payload = Encoding.UTF8.GetString(MessageJson.Serialize(message)),
        CorrelationId = message.OrderId,
        OccurredAt = utcNow,
    };

    internal void MarkSent(DateTime utcNow)
    {
        SentAt = utcNow;
        Attempts++;
        LastError = null;
        NextAttemptAt = null;
    }

    /// <summary>Records a failed publish and schedules the next try with exponential back-off (2, 4, 8 … max 60 s).</summary>
    internal void MarkFailed(string error, DateTime utcNow)
    {
        Attempts++;
        LastError = error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;
        NextAttemptAt = utcNow + TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, Math.Min(Attempts, 6))));
    }
}
