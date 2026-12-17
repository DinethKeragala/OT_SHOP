using Authentication;
using Microsoft.EntityFrameworkCore;
using ProductService.Application;
using ProductService.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ProductDb")
    ?? throw new InvalidOperationException("Connection string 'ProductDb' is not configured.");

builder.Services.AddDbContext<ProductDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ProductCatalogService>();

// Access tokens from IdentityService (ADR-0013). Every endpoint needs a signed-in caller unless marked anonymous.
builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck<ProductDbContext>();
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
        options.SwaggerEndpoint("/openapi/v1.json", "ProductService v1");
        options.RoutePrefix = "swagger";
    });

    // Development convenience only. Other environments apply migrations as a deploy step.
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<ProductDbContext>().Database.MigrateAsync();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

// Lets the integration tests use WebApplicationFactory<Program>.
public partial class Program;
