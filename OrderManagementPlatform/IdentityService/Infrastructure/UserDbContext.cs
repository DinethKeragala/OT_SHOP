using IdentityService.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace IdentityService.Infrastructure;

/// <summary>
/// identity_db. The ASP.NET Core Identity tables keep their standard names (AspNetUsers, AspNetRoles, …);
/// tables of our own use snake_case like the other services.
/// </summary>
public sealed class UserDbContext(DbContextOptions<UserDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>().Property(u => u.CreatedAt);

        // The roles are reference data: seeded by the migration, in every environment.
        builder.Entity<IdentityRole<Guid>>().HasData(
            Role(Domain.Roles.CustomerId, Domain.Roles.Customer),
            Role(Domain.Roles.AdminId, Domain.Roles.Admin));

        builder.Entity<RefreshToken>(b =>
        {
            b.ToTable("refresh_tokens");
            b.HasKey(t => t.Id);
            b.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(t => t.UserId).HasColumnName("user_id");
            b.Property(t => t.FamilyId).HasColumnName("family_id");
            b.Property(t => t.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsRequired();
            b.Property(t => t.CreatedAt).HasColumnName("created_at");
            b.Property(t => t.ExpiresAt).HasColumnName("expires_at");
            b.Property(t => t.RevokedAt).HasColumnName("revoked_at");
            b.Property(t => t.ReplacedById).HasColumnName("replaced_by_id");
            b.Property(t => t.Version).IsRowVersion(); // xmin

            b.HasIndex(t => t.TokenHash).IsUnique();
            b.HasIndex(t => t.FamilyId);
            b.HasOne<AppUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    // Fixed concurrency stamps keep the seed data identical between migrations.
    private static IdentityRole<Guid> Role(Guid id, string name) => new()
    {
        Id = id,
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = id.ToString(),
    };
}
