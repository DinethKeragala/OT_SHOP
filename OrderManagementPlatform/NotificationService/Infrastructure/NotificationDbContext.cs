using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using NotificationService.Domain;

namespace NotificationService.Infrastructure;

public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options) : DbContext(options)
{
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Notification>(b =>
        {
            b.ToTable("notifications");
            b.HasKey(n => n.Id);
            b.Property(n => n.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(n => n.OrderId).HasColumnName("order_id");
            b.Property(n => n.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(32);
            b.Property(n => n.Recipient).HasColumnName("recipient").HasMaxLength(Notification.RecipientMaxLength).IsRequired();
            b.Property(n => n.Subject).HasColumnName("subject").HasMaxLength(Notification.SubjectMaxLength).IsRequired();
            b.Property(n => n.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
            b.Property(n => n.Attempts).HasColumnName("attempts");
            b.Property(n => n.LastError).HasColumnName("last_error").HasMaxLength(Notification.ErrorMaxLength);
            b.Property(n => n.CreatedAt).HasColumnName("created_at");
            b.Property(n => n.SentAt).HasColumnName("sent_at");
            b.HasIndex(n => new { n.OrderId, n.Type }).IsUnique(); // one email per order and kind: duplicates are not sent
        });

        // Required by the shared messaging library, which runs an outbox publisher for every service.
        // NotificationService publishes nothing, so the table stays empty.
        modelBuilder.AddOutbox();
    }
}
