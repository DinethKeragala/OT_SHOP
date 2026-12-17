using IdentityService.Domain;
using Microsoft.AspNetCore.Identity;

namespace IdentityService.Infrastructure;

/// <summary>Development only: creates the admin account from the <c>SeedAdmin</c> section if it does not exist.</summary>
internal static class AdminSeeder
{
    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        var email = configuration["SeedAdmin:Email"];
        var password = configuration["SeedAdmin:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) return;

        var users = services.GetRequiredService<UserManager<AppUser>>();
        if (await users.FindByEmailAsync(email) is not null) return;

        var admin = new AppUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            CreatedAt = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime,
        };
        var created = await users.CreateAsync(admin, password);
        if (created.Succeeded)
            created = await users.AddToRolesAsync(admin, [Roles.Customer, Roles.Admin]);

        if (created.Succeeded)
            logger.LogInformation("Seeded admin user {Email}.", email);
        else
            logger.LogWarning("Could not seed admin user {Email}: {Errors}", email, string.Join(" ", created.Errors.Select(e => e.Description)));
    }
}
