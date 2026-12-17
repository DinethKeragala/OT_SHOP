using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ApiGateway.IntegrationTests;

/// <summary>
/// Runs the gateway in memory. Every service is replaced by one stub on a real local port that echoes what it received,
/// so the tests see exactly what the gateway forwarded. The cart service is "down" (nothing listens on its address).
/// </summary>
public sealed class GatewayFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly string[] Clusters = ["identity", "product", "inventory", "order", "payment", "notification"];
    public const string DownCluster = "cart";

    private readonly WebApplication _stub = CreateStub();
    private string _stubUrl = "";

    private static WebApplication CreateStub()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.Run(context => context.Response.WriteAsJsonAsync(new EchoResponse(
            context.Request.Method,
            context.Request.Path.Value ?? "",
            context.Request.QueryString.Value ?? "",
            context.Request.Headers.Authorization.ToString(),
            context.Request.Headers["X-Forwarded-For"].ToString())));
        return app;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var cluster in Clusters)
            builder.UseSetting($"ReverseProxy:Clusters:{cluster}:Destinations:stub:Address", _stubUrl);
        // Port 9 (discard) has nothing listening locally: requests fail to connect.
        builder.UseSetting($"ReverseProxy:Clusters:{DownCluster}:Destinations:stub:Address", "http://127.0.0.1:9");
    }

    public async Task InitializeAsync()
    {
        await _stub.StartAsync();
        _stubUrl = _stub.Urls.First();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _stub.DisposeAsync();
    }
}

public sealed record EchoResponse(string Method, string Path, string Query, string Authorization, string ForwardedFor);
