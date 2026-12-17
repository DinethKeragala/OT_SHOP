using System.Net;
using System.Net.Http.Json;
using IdentityService.Application;
using IdentityService.Domain;

namespace IdentityService.IntegrationTests;

[Collection(IdentityApiCollection.Name)]
public sealed class UsersApiTests(IdentityApiFactory factory)
{
    [Fact]
    public async Task Customers_cannot_use_admin_endpoints()
    {
        var email = IdentityApiFactory.NewEmail("customer");
        var id = await factory.CreateUserAsync(email, Roles.Customer);
        var customer = await factory.CreateClientForAsync(email);

        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync($"/api/users/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await customer.PutAsJsonAsync($"/api/users/{id}/roles", new { roles = new[] { Roles.Admin } })).StatusCode);
    }

    [Fact]
    public async Task Admin_can_find_a_user_and_change_their_roles()
    {
        var adminEmail = IdentityApiFactory.NewEmail("admin");
        await factory.CreateUserAsync(adminEmail, Roles.Customer, Roles.Admin);
        var admin = await factory.CreateClientForAsync(adminEmail);

        var email = IdentityApiFactory.NewEmail("promoted");
        var id = await factory.CreateUserAsync(email, Roles.Customer);

        var list = await admin.GetFromJsonAsync<PagedResponse<UserResponse>>($"/api/users?search={email[..20]}");
        Assert.Equal([id], list!.Items.Select(u => u.Id));

        var update = await admin.PutAsJsonAsync($"/api/users/{id}/roles", new { roles = new[] { "admin", Roles.Customer } });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal([Roles.Admin, Roles.Customer], (await update.Content.ReadFromJsonAsync<UserResponse>())!.Roles);

        // The new role is in tokens issued from now on.
        var promoted = await factory.CreateClientForAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await promoted.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Unknown_roles_are_rejected()
    {
        var adminEmail = IdentityApiFactory.NewEmail("admin");
        await factory.CreateUserAsync(adminEmail, Roles.Admin);
        var admin = await factory.CreateClientForAsync(adminEmail);
        var id = await factory.CreateUserAsync(IdentityApiFactory.NewEmail(), Roles.Customer);

        var response = await admin.PutAsJsonAsync($"/api/users/{id}/roles", new { roles = new[] { "Superuser" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_admin_cannot_remove_their_own_admin_role()
    {
        var adminEmail = IdentityApiFactory.NewEmail("admin");
        var adminId = await factory.CreateUserAsync(adminEmail, Roles.Admin);
        var admin = await factory.CreateClientForAsync(adminEmail);

        var response = await admin.PutAsJsonAsync($"/api/users/{adminId}/roles", new { roles = new[] { Roles.Customer } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_user_is_404()
    {
        var adminEmail = IdentityApiFactory.NewEmail("admin");
        await factory.CreateUserAsync(adminEmail, Roles.Admin);
        var admin = await factory.CreateClientForAsync(adminEmail);

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/users/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.PutAsJsonAsync($"/api/users/{Guid.NewGuid()}/roles", new { roles = new[] { Roles.Customer } })).StatusCode);
    }
}
