using Microsoft.Extensions.Options;
using PaymentService.Infrastructure;

namespace PaymentService.UnitTests;

public class MockPaymentGatewayTests
{
    private static MockPaymentGateway Gateway(decimal declineAbove = 1000m) =>
        new(Options.Create(new MockPaymentGatewayOptions { DeclineAmountsAbove = declineAbove, ProcessingDelay = TimeSpan.Zero }),
            TimeProvider.System);

    [Theory]
    [InlineData("0.01")]
    [InlineData("999.99")]
    [InlineData("1000")]
    public async Task Approves_amounts_up_to_the_limit(string amount)
    {
        var result = await Gateway().ChargeAsync(Guid.NewGuid(), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), "USD", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Null(result.DeclineReason);
    }

    [Fact]
    public async Task Declines_amounts_above_the_limit()
    {
        var result = await Gateway().ChargeAsync(Guid.NewGuid(), 1000.01m, "USD", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("Card declined", result.DeclineReason);
    }

    [Fact]
    public async Task Limit_is_configurable()
    {
        var result = await Gateway(declineAbove: 10m).ChargeAsync(Guid.NewGuid(), 10.50m, "EUR", CancellationToken.None);
        Assert.False(result.Succeeded);
    }
}
