namespace NotificationService.Application;

/// <summary>An email ready to send: plain text, with an HTML alternative.</summary>
public sealed record EmailMessage(string To, string Subject, string TextBody, string HtmlBody);

/// <summary>Delivers emails. Throws when the email could not be handed over; the event is then retried.</summary>
public interface INotificationSender
{
    Task SendAsync(EmailMessage email, CancellationToken ct);
}
