using Authentication;
using Contracts.Payment;
using Messaging;
using Microsoft.EntityFrameworkCore;
using PaymentService.Application;
using PaymentService.Consumers;
using PaymentService.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("PaymentDb")
    ?? throw new InvalidOperationException("Connection string 'PaymentDb' is not configured.");

builder.Services.AddDbContext<PaymentDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<PaymentProcessor>();

// Mock provider (ADR-0011): replace this line to use a real one.
builder.Services.Configure<MockPaymentGatewayOptions>(builder.Configuration.GetSection(MockPaymentGatewayOptions.SectionName));
builder.Services.AddSingleton<IPaymentGateway, MockPaymentGateway>();

// RabbitMQ: payment.process in, payment.completed / payment.failed out through the outbox (docs: Messaging).
builder.Services.AddRabbitMqMessaging<PaymentDbContext>(builder.Configuration, serviceName: "payment")
    .AddHandler<ProcessPayment, ProcessPaymentHandler>();

// Access tokens from IdentityService (ADR-0013). Every endpoint needs a signed-in caller unless marked anonymous.
builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddDbContextCheck<PaymentDbContext>();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "PaymentService v1");
        options.RoutePrefix = "swagger";
    });

    // Development convenience only. Other environments apply migrations as a deploy step.
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.MigrateAsync();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

// Lets the integration tests use WebApplicationFactory<Program>.
public partial class Program;
