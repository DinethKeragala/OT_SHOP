using Authentication;
using Contracts.Inventory;
using InventoryService.Application;
using InventoryService.Consumers;
using InventoryService.Infrastructure;
using Messaging;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("InventoryDb")
    ?? throw new InvalidOperationException("Connection string 'InventoryDb' is not configured.");

builder.Services.AddDbContext<InventoryDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<ReservationOptions>(builder.Configuration.GetSection(ReservationOptions.SectionName));
builder.Services.AddScoped<StockService>();
builder.Services.AddScoped<ReservationService>();
builder.Services.AddHostedService<ReservationExpiryJob>();

// RabbitMQ: commands from the order saga in, replies out through the outbox (docs: Messaging).
builder.Services.AddRabbitMqMessaging<InventoryDbContext>(builder.Configuration, serviceName: "inventory")
    .AddHandler<ReserveInventory, ReserveInventoryHandler>()
    .AddHandler<CommitInventory, CommitInventoryHandler>()
    .AddHandler<ReleaseInventory, ReleaseInventoryHandler>();

// Access tokens from IdentityService (ADR-0013). Every endpoint needs a signed-in caller unless marked anonymous.
builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck<InventoryDbContext>();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        // Reads the document produced by Microsoft.AspNetCore.OpenApi; no Swashbuckle generator involved.
        options.SwaggerEndpoint("/openapi/v1.json", "InventoryService v1");
        options.RoutePrefix = "swagger";
    });

    // Development convenience only. Other environments apply migrations as a deploy step.
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.MigrateAsync();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

// Lets the integration tests use WebApplicationFactory<Program>.
public partial class Program;
