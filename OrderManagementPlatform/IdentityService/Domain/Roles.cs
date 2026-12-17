namespace IdentityService.Domain;

/// <summary>The roles a token can carry. Other services authorize on these names.</summary>
public static class Roles
{
    /// <summary>Every registered user. Can shop: cart, own orders.</summary>
    public const string Customer = "Customer";

    /// <summary>Manages the catalogue, stock and users. Sees all orders.</summary>
    public const string Admin = "Admin";

    public static readonly IReadOnlyList<string> All = [Customer, Admin];

    // Fixed ids so the roles can be seeded by a migration in every environment.
    internal static readonly Guid CustomerId = Guid.Parse("8d0b5c1e-2f4a-4e7b-9c3d-1a2b3c4d5e01");
    internal static readonly Guid AdminId = Guid.Parse("8d0b5c1e-2f4a-4e7b-9c3d-1a2b3c4d5e02");
}
