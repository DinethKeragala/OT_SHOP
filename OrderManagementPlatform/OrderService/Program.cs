using Authentication;
using Contracts.Inventory;
using Contracts.Payment;
using Messaging;
using Microsoft.EntityFrameworkCore;
using OrderService.Application;
using OrderService.Consumers;
using OrderService.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("OrderDb")
    ?? throw new InvalidOperationException("Connection string 'OrderDb' is not configured.");
var productServiceUrl = builder.Configuration["Services:ProductService"]
    ?? throw new InvalidOperationException("'Services:ProductService' (ProductService base URL) is not configured.");

builder.Services.AddDbContext<OrderDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<SagaOptions>(builder.Configuration.GetSection(SagaOptions.SectionName));
builder.Services.AddScoped<OrderPlacementService>();
builder.Services.AddScoped<OrderSaga>();
builder.Services.AddHostedService<OrderTimeoutJob>();

// Prices come from ProductService when an order is placed (ADR-0009).
builder.Services.AddHttpClient<IProductCatalog, ProductCatalogClient>(client =>
{
    client.BaseAddress = new Uri(productServiceUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(5);
});

// RabbitMQ: saga replies in, saga commands and order events out through the outbox (docs: Messaging).
builder.Services.AddRabbitMqMessaging<OrderDbContext>(builder.Configuration, serviceName: "order")
    .AddHandler<InventoryReserved, InventoryReservedHandler>()
    .AddHandler<InventoryReservationFailed, InventoryReservationFailedHandler>()
    .AddHandler<InventoryReservationExpired, InventoryReservationExpiredHandler>()
    .AddHandler<PaymentCompleted, PaymentCompletedHandler>()
    .AddHandler<PaymentFailed, PaymentFailedHandler>();

// Access tokens from IdentityService (ADR-0013). Every endpoint needs a signed-in caller unless marked anonymous.
builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck<OrderDbContext>();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "OrderService v1");
        options.RoutePrefix = "swagger";
    });

    // Development convenience only. Other environments apply migrations as a deploy step.
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<OrderDbContext>().Database.MigrateAsync();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

// Lets the integration tests use WebApplicationFactory<Program>.
public partial class Program;
