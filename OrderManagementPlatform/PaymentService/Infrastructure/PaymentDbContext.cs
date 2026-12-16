using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using PaymentService.Domain;

namespace PaymentService.Infrastructure;

public sealed class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : DbContext(options)
{
    public DbSet<Payment> Payments => Set<Payment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Payment>(b =>
        {
            b.ToTable("payments");
            b.HasKey(p => p.Id);
            b.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(p => p.OrderId).HasColumnName("order_id");
            b.HasIndex(p => p.OrderId).IsUnique(); // one payment per order: never charge twice
            b.Property(p => p.Amount).HasColumnName("amount").HasPrecision(18, 2);
            b.Property(p => p.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
            b.Property(p => p.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
            b.Property(p => p.FailureReason).HasColumnName("failure_reason").HasMaxLength(Payment.ReasonMaxLength);
            b.Property(p => p.CreatedAt).HasColumnName("created_at");
        });
        modelBuilder.AddOutbox(); // replies to the saga
    }
}
