var builder = WebApplication.CreateBuilder(args);

// Routes and service addresses come from the ReverseProxy section (docs: ApiGateway).
// The gateway does not check tokens: it passes the Authorization header on, and each service checks it (ADR-0013).
builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
builder.Services.AddHealthChecks();

var app = builder.Build();

app.MapHealthChecks("/health");
app.MapReverseProxy();

app.Run();

// Lets the integration tests use WebApplicationFactory<Program>.
public partial class Program;
