using CartService.Domain;
using Microsoft.EntityFrameworkCore;

namespace CartService.Infrastructure;

/// <summary>cart_db: one row per cart in <c>carts</c>, its products in <c>cart_lines</c>.</summary>
public sealed class CartDbContext(DbContextOptions<CartDbContext> options) : DbContext(options)
{
    public DbSet<Cart> Carts => Set<Cart>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Cart>(b =>
        {
            b.ToTable("carts");
            b.HasKey(c => c.CustomerId);
            b.Property(c => c.CustomerId).HasColumnName("customer_id").ValueGeneratedNever();
            b.Property(c => c.CreatedAt).HasColumnName("created_at");
            b.Property(c => c.UpdatedAt).HasColumnName("updated_at");
            b.Property(c => c.Version).IsRowVersion(); // xmin; every change sets UpdatedAt, so the cart row is always checked
            b.Ignore(c => c.IsEmpty);

            b.OwnsMany(c => c.Lines, line =>
            {
                line.ToTable("cart_lines", t => t.HasCheckConstraint("ck_cart_lines_quantity_positive", "quantity > 0"));
                line.WithOwner().HasForeignKey("CustomerId");
                line.Property<Guid>("CustomerId").HasColumnName("customer_id");
                line.Property(l => l.ProductId).HasColumnName("product_id");
                line.Property(l => l.Quantity).HasColumnName("quantity");
                // A database-generated key: with a key we set ourselves (customer, product), EF cannot tell a new line
                // from an existing one and would UPDATE instead of INSERT. The unique index keeps one line per product.
                line.Property<long>("Id").HasColumnName("id").UseIdentityAlwaysColumn();
                line.HasKey("Id");
                line.HasIndex("CustomerId", nameof(CartLine.ProductId)).IsUnique();
            });
            b.Navigation(c => c.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        });
    }
}
