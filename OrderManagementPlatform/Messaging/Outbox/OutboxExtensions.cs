using Contracts.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Messaging.Outbox;

public static class OutboxExtensions
{
    /// <summary>
    /// Queues a message for publishing. It is stored by the next <c>SaveChanges</c>, in the same transaction as the
    /// other changes, and published afterwards by the outbox publisher.
    /// </summary>
    public static void AddToOutbox<T>(this DbContext db, T message, DateTime utcNow) where T : IMessage =>
        db.Set<OutboxMessage>().Add(OutboxMessage.Create(message, utcNow));

    /// <summary>Maps the <c>outbox_messages</c> table. Call from <c>OnModelCreating</c>, then add a migration.</summary>
    public static ModelBuilder AddOutbox(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>(b =>
        {
            b.ToTable("outbox_messages");
            b.HasKey(m => m.Id);
            b.Property(m => m.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(m => m.Exchange).HasColumnName("exchange").HasMaxLength(100).IsRequired();
            b.Property(m => m.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
            b.Property(m => m.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
            b.Property(m => m.CorrelationId).HasColumnName("correlation_id");
            b.Property(m => m.OccurredAt).HasColumnName("occurred_at");
            b.Property(m => m.SentAt).HasColumnName("sent_at");
            b.Property(m => m.Attempts).HasColumnName("attempts");
            b.Property(m => m.NextAttemptAt).HasColumnName("next_attempt_at");
            b.Property(m => m.LastError).HasColumnName("last_error").HasMaxLength(OutboxMessage.MaxErrorLength);

            // The publisher only reads unsent rows; this partial index stays small however many rows were sent.
            b.HasIndex(m => m.OccurredAt).HasDatabaseName("ix_outbox_messages_unsent").HasFilter("sent_at IS NULL");
            b.HasIndex(m => m.SentAt).HasDatabaseName("ix_outbox_messages_sent_at");
        });
        return modelBuilder;
    }
}
