using Authentication;
using Contracts.Orders;
using Messaging;
using Microsoft.EntityFrameworkCore;
using NotificationService.Application;
using NotificationService.Consumers;
using NotificationService.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("NotificationDb")
    ?? throw new InvalidOperationException("Connection string 'NotificationDb' is not configured.");

builder.Services.AddDbContext<NotificationDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<NotificationDispatcher>();

// Email over SMTP (ADR-0015); Mailpit in Development.
builder.Services.AddOptions<SmtpOptions>()
    .Bind(builder.Configuration.GetSection(SmtpOptions.SectionName))
    .Validate(o => !string.IsNullOrWhiteSpace(o.Host) && !string.IsNullOrWhiteSpace(o.FromAddress), "Smtp:Host and Smtp:FromAddress are required.")
    .ValidateOnStart();
builder.Services.AddSingleton<INotificationSender, SmtpNotificationSender>();

// RabbitMQ: order.confirmed / order.cancelled in (docs: Messaging). Nothing is published.
builder.Services.AddRabbitMqMessaging<NotificationDbContext>(builder.Configuration, serviceName: "notification")
    .AddHandler<OrderConfirmed, OrderConfirmedHandler>()
    .AddHandler<OrderCancelled, OrderCancelledHandler>();

// Access tokens from IdentityService (ADR-0013). Every endpoint needs a signed-in caller unless marked anonymous.
builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddDbContextCheck<NotificationDbContext>();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "NotificationService v1");
        options.RoutePrefix = "swagger";
    });

    // Development convenience only. Other environments apply migrations as a deploy step.
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().Database.MigrateAsync();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

// Lets the integration tests use WebApplicationFactory<Program>.
public partial class Program;
