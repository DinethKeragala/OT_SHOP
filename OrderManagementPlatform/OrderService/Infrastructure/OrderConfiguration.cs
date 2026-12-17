using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderService.Domain;

namespace OrderService.Infrastructure;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders", t => t.HasCheckConstraint("ck_orders_total_non_negative", "total >= 0"));
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(o => o.CustomerId).HasColumnName("customer_id");
        builder.Property(o => o.CustomerEmail).HasColumnName("customer_email").HasMaxLength(Order.EmailMaxLength).IsRequired();
        builder.Property(o => o.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        builder.Property(o => o.Currency).HasColumnName("currency").HasMaxLength(3).IsFixedLength().IsRequired();
        builder.Property(o => o.Total).HasColumnName("total").HasPrecision(18, 2);
        builder.Property(o => o.Deadline).HasColumnName("deadline");
        builder.Property(o => o.CancellationReason).HasColumnName("cancellation_reason").HasMaxLength(Order.ReasonMaxLength);
        builder.Property(o => o.PaymentId).HasColumnName("payment_id");
        builder.Property(o => o.CreatedAt).HasColumnName("created_at");
        builder.Property(o => o.UpdatedAt).HasColumnName("updated_at");
        builder.Property(o => o.Version).IsRowVersion();
        builder.Ignore(o => o.IsFinal);

        builder.HasIndex(o => o.CreatedAt);
        builder.HasIndex(o => new { o.CustomerId, o.CreatedAt }); // "my orders", newest first
        // The timeout job only looks at orders still waiting; keep that index small.
        builder.HasIndex(o => o.Deadline).HasFilter("status IN ('AwaitingStock', 'AwaitingPayment')");

        builder.OwnsMany(o => o.Lines, line =>
        {
            line.ToTable("order_lines", t => t.HasCheckConstraint("ck_order_lines_quantity_positive", "quantity > 0"));
            line.WithOwner().HasForeignKey("OrderId");
            line.Property<Guid>("OrderId").HasColumnName("order_id");
            line.Property(l => l.ProductId).HasColumnName("product_id");
            line.Property(l => l.Sku).HasColumnName("sku").HasMaxLength(64).IsRequired();
            line.Property(l => l.ProductName).HasColumnName("product_name").HasMaxLength(200).IsRequired();
            line.Property(l => l.UnitPrice).HasColumnName("unit_price").HasPrecision(18, 2);
            line.Property(l => l.Quantity).HasColumnName("quantity");
            line.Ignore(l => l.LineTotal);
            line.HasKey("OrderId", nameof(OrderLine.ProductId));
        });
        builder.Navigation(o => o.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
