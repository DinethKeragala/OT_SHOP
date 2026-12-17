using NotificationService.Application;

namespace NotificationService.UnitTests;

public class EmailTemplatesTests
{
    private static readonly Guid OrderId = Guid.Parse("01a2838f-cd38-7ddf-9f48-e1f59e37f64b");

    [Fact]
    public void Confirmed_email_names_the_order_and_the_amount()
    {
        var email = EmailTemplates.OrderConfirmed("alice@example.com", OrderId, 1234.5m, "USD");

        Assert.Equal("alice@example.com", email.To);
        Assert.Equal("Your order 01a2838f is confirmed", email.Subject);
        Assert.Contains(OrderId.ToString(), email.TextBody);
        Assert.Contains("1,234.50 USD", email.TextBody);
        Assert.Contains("1,234.50 USD", email.HtmlBody);
    }

    [Fact]
    public void Confirmed_email_without_an_amount_leaves_it_out()
    {
        var email = EmailTemplates.OrderConfirmed("alice@example.com", OrderId, null, null);

        Assert.DoesNotContain("charged", email.TextBody);
        Assert.Contains("is confirmed.", email.TextBody);
    }

    [Fact]
    public void Cancelled_email_gives_the_reason()
    {
        var email = EmailTemplates.OrderCancelled("bob@example.com", OrderId, "Payment failed: Card declined", 1200m, "EUR");

        Assert.Equal("Your order 01a2838f was cancelled", email.Subject);
        Assert.Contains("Reason: Payment failed: Card declined", email.TextBody);
        Assert.Contains("1,200.00 EUR", email.TextBody);
    }

    [Fact]
    public void Values_are_HTML_encoded_in_the_HTML_body()
    {
        var email = EmailTemplates.OrderCancelled("bob@example.com", OrderId, "<script>alert(1)</script>", null, null);

        Assert.DoesNotContain("<script>", email.HtmlBody);
        Assert.Contains("&lt;script&gt;", email.HtmlBody);
        Assert.Contains("<script>", email.TextBody); // plain text is not HTML
    }
}
