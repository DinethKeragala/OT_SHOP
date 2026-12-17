using System.Globalization;
using System.Net;

namespace NotificationService.Application;

/// <summary>The order emails. Plain text plus simple HTML; values put into HTML are encoded.</summary>
public static class EmailTemplates
{
    public static EmailMessage OrderConfirmed(string to, Guid orderId, decimal? total, string? currency)
    {
        var shortId = Short(orderId);
        var amount = Amount(total, currency);
        var subject = $"Your order {shortId} is confirmed";
        var text = $"""
            Thank you for your order!

            Order {orderId} is confirmed{(amount is null ? "" : $" and {amount} has been charged")}.
            We will let you know when it ships.

            OT Shop
            """;
        var html = $"""
            <p>Thank you for your order!</p>
            <p>Order <strong>{orderId}</strong> is confirmed{(amount is null ? "" : $" and <strong>{WebUtility.HtmlEncode(amount)}</strong> has been charged")}.
            We will let you know when it ships.</p>
            <p>OT Shop</p>
            """;
        return new EmailMessage(to, subject, text, html);
    }

    public static EmailMessage OrderCancelled(string to, Guid orderId, string reason, decimal? total, string? currency)
    {
        var shortId = Short(orderId);
        var amount = Amount(total, currency);
        var subject = $"Your order {shortId} was cancelled";
        var text = $"""
            We are sorry: order {orderId}{(amount is null ? "" : $" ({amount})")} was cancelled.

            Reason: {reason}

            Any stock held for you has been released.

            OT Shop
            """;
        var html = $"""
            <p>We are sorry: order <strong>{orderId}</strong>{(amount is null ? "" : $" ({WebUtility.HtmlEncode(amount)})")} was cancelled.</p>
            <p>Reason: {WebUtility.HtmlEncode(reason)}</p>
            <p>Any stock held for you has been released.</p>
            <p>OT Shop</p>
            """;
        return new EmailMessage(to, subject, text, html);
    }

    /// <summary>First block of the id: enough for a subject line; the full id is in the body.</summary>
    private static string Short(Guid orderId) => orderId.ToString()[..8];

    private static string? Amount(decimal? total, string? currency) =>
        total is { } t ? $"{t.ToString("N2", CultureInfo.InvariantCulture)} {currency}".Trim() : null;
}
