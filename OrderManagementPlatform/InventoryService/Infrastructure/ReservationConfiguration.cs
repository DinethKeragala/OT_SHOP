using InventoryService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryService.Infrastructure;

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> builder)
    {
        builder.ToTable("reservations");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();

        // One reservation per order: makes reserving idempotent and guards concurrent duplicates.
        builder.Property(r => r.OrderId).HasColumnName("order_id");
        builder.HasIndex(r => r.OrderId).IsUnique();

        builder.Property(r => r.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.ExpiresAt).HasColumnName("expires_at");
        builder.Property(r => r.CreatedAt).HasColumnName("created_at");
        builder.Property(r => r.UpdatedAt).HasColumnName("updated_at");
        builder.Property(r => r.Version).IsRowVersion();

        // Partial index for the planned expiry job, which looks for pending reservations past their expiry.
        builder.HasIndex(r => r.ExpiresAt).HasFilter("status = 'Pending'");

        builder.OwnsMany(r => r.Lines, line =>
        {
            line.ToTable("reservation_lines", t => t.HasCheckConstraint("ck_reservation_lines_quantity_positive", "quantity > 0"));
            line.WithOwner().HasForeignKey("ReservationId");
            line.Property<Guid>("ReservationId").HasColumnName("reservation_id");
            line.Property(l => l.ProductId).HasColumnName("product_id");
            line.Property(l => l.Quantity).HasColumnName("quantity");
            line.HasKey("ReservationId", nameof(ReservationLine.ProductId));
        });
        builder.Navigation(r => r.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
