using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Options;
using NotificationService.Application;
using NotificationService.Infrastructure;

namespace NotificationService.IntegrationTests;

/// <summary>The real SMTP sender against a throwaway Mailpit container, the same server used in Development (ADR-0015).</summary>
public sealed class SmtpSenderTests : IAsyncLifetime
{
    private const int SmtpPort = 1025;
    private const int ApiPort = 8025;

    private readonly IContainer _mailpit = new ContainerBuilder("axllent/mailpit:v1.35.1")
        .WithPortBinding(SmtpPort, true)
        .WithPortBinding(ApiPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(ApiPort).ForPath("/livez")))
        .Build();

    public Task InitializeAsync() => _mailpit.StartAsync();
    public async Task DisposeAsync() => await _mailpit.DisposeAsync();

    [Fact]
    public async Task Sends_a_text_and_HTML_email_over_SMTP()
    {
        var sender = new SmtpNotificationSender(Options.Create(new SmtpOptions
        {
            Host = _mailpit.Hostname,
            Port = _mailpit.GetMappedPublicPort(SmtpPort),
            EnableSsl = false,
            FromAddress = "orders@otshop.local",
            FromName = "OT Shop",
        }));
        var orderId = Guid.NewGuid();

        await sender.SendAsync(EmailTemplates.OrderConfirmed("alice@example.com", orderId, 91m, "USD"), CancellationToken.None);

        using var http = new HttpClient { BaseAddress = new Uri($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(ApiPort)}") };
        var list = await http.GetFromJsonAsync<JsonElement>("/api/v1/messages");
        var message = Assert.Single(list.GetProperty("messages").EnumerateArray());
        Assert.Equal($"Your order {orderId.ToString()[..8]} is confirmed", message.GetProperty("Subject").GetString());
        Assert.Equal("alice@example.com", message.GetProperty("To")[0].GetProperty("Address").GetString());
        Assert.Equal("orders@otshop.local", message.GetProperty("From").GetProperty("Address").GetString());

        var full = await http.GetFromJsonAsync<JsonElement>($"/api/v1/message/{message.GetProperty("ID").GetString()}");
        Assert.Contains("91.00 USD", full.GetProperty("Text").GetString());
        Assert.Contains("<strong>", full.GetProperty("HTML").GetString());
    }
}
