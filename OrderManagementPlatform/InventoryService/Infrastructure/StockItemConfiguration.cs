using InventoryService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryService.Infrastructure;

internal sealed class StockItemConfiguration : IEntityTypeConfiguration<StockItem>
{
    public void Configure(EntityTypeBuilder<StockItem> builder)
    {
        builder.ToTable("stock_items", t =>
        {
            // Last guard for the domain invariant 0 <= reserved <= on_hand.
            t.HasCheckConstraint("ck_stock_items_on_hand_non_negative", "on_hand >= 0");
            t.HasCheckConstraint("ck_stock_items_reserved_within_on_hand", "reserved >= 0 AND reserved <= on_hand");
        });

        builder.HasKey(s => s.ProductId);
        builder.Property(s => s.ProductId).HasColumnName("product_id").ValueGeneratedNever();
        builder.Property(s => s.OnHand).HasColumnName("on_hand");
        builder.Property(s => s.Reserved).HasColumnName("reserved");
        builder.Ignore(s => s.Available);
        builder.Property(s => s.CreatedAt).HasColumnName("created_at");
        builder.Property(s => s.UpdatedAt).HasColumnName("updated_at");

        // uint + IsRowVersion maps to PostgreSQL's xmin system column (optimistic concurrency).
        builder.Property(s => s.Version).IsRowVersion();
    }
}
