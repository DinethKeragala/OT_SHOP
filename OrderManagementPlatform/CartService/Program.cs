using Authentication;
using CartService.Application;
using CartService.Infrastructure;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("CartDb")
    ?? throw new InvalidOperationException("Connection string 'CartDb' is not configured.");
var productServiceUrl = builder.Configuration["Services:ProductService"]
    ?? throw new InvalidOperationException("'Services:ProductService' (ProductService base URL) is not configured.");
var orderServiceUrl = builder.Configuration["Services:OrderService"]
    ?? throw new InvalidOperationException("'Services:OrderService' (OrderService base URL) is not configured.");

builder.Services.AddDbContext<CartDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ShoppingCartService>();
builder.Services.AddScoped<CheckoutService>();

// Product names and prices for display; checked again by OrderService at checkout (ADR-0009).
builder.Services.AddHttpClient<IProductCatalog, ProductCatalogClient>(client =>
{
    client.BaseAddress = new Uri(productServiceUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(5);
});

// Checkout places the order in OrderService with the customer's token (ADR-0014).
builder.Services.AddHttpClient<IOrderPlacement, OrderPlacementClient>(client =>
{
    client.BaseAddress = new Uri(orderServiceUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(10);
});

// Access tokens from IdentityService (ADR-0013). Every endpoint needs a signed-in caller unless marked anonymous.
builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck<CartDbContext>();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "CartService v1");
        options.RoutePrefix = "swagger";
    });

    // Development convenience only. Other environments apply migrations as a deploy step.
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<CartDbContext>().Database.MigrateAsync();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

// Lets the integration tests use WebApplicationFactory<Program>.
public partial class Program;
