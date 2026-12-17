namespace NotificationService.Domain;

public enum NotificationType
{
    OrderConfirmed,
    OrderCancelled,
}

public enum NotificationStatus
{
    /// <summary>Not sent yet; sending failed so far (see <see cref="Notification.LastError"/>) or is in progress.</summary>
    Pending,
    Sent,

    /// <summary>Every delivery attempt failed; the event is in the dead-letter queue.</summary>
    Failed,
}

/// <summary>
/// One email about one order. At most one per order and type (unique index), so a repeated event does not
/// send the email again once it was sent.
/// </summary>
public sealed class Notification
{
    public const int RecipientMaxLength = 256;
    public const int SubjectMaxLength = 200;
    public const int ErrorMaxLength = 1000;

    private Notification() { } // EF Core

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public NotificationType Type { get; private set; }
    public string Recipient { get; private set; } = null!;
    public string Subject { get; private set; } = null!;
    public NotificationStatus Status { get; private set; }

    /// <summary>How many times sending was tried.</summary>
    public int Attempts { get; private set; }

    public string? LastError { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? SentAt { get; private set; }

    public static Notification Create(Guid orderId, NotificationType type, string recipient, string subject, DateTime utcNow) => new()
    {
        Id = Guid.CreateVersion7(utcNow),
        OrderId = orderId,
        Type = type,
        Recipient = recipient,
        Subject = subject,
        Status = NotificationStatus.Pending,
        CreatedAt = utcNow,
    };

    public void MarkSent(DateTime utcNow)
    {
        Attempts++;
        Status = NotificationStatus.Sent;
        SentAt = utcNow;
        LastError = null;
    }

    /// <param name="final">True when no more attempts will be made.</param>
    public void MarkFailed(string error, bool final)
    {
        Attempts++;
        LastError = error.Length > ErrorMaxLength ? error[..ErrorMaxLength] : error;
        Status = final ? NotificationStatus.Failed : NotificationStatus.Pending;
    }
}
