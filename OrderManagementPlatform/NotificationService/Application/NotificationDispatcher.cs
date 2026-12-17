using Messaging;
using Messaging.Consuming;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NotificationService.Domain;
using NotificationService.Infrastructure;
using Npgsql;

namespace NotificationService.Application;

public sealed record NotificationResponse(
    Guid Id, Guid OrderId, string Type, string Recipient, string Subject, string Status,
    int Attempts, string? LastError, DateTime CreatedAt, DateTime? SentAt)
{
    public static NotificationResponse From(Notification n) =>
        new(n.Id, n.OrderId, n.Type.ToString(), n.Recipient, n.Subject, n.Status.ToString(),
            n.Attempts, n.LastError, n.CreatedAt, n.SentAt);
}

/// <summary>
/// Sends one email per order event and records it. Works on the DbContext directly (ADR-0002).
/// Delivery is at least once: if the process stops between sending and recording, the email is sent again.
/// </summary>
public sealed class NotificationDispatcher(
    NotificationDbContext db,
    INotificationSender sender,
    IOptions<RabbitMqOptions> rabbit,
    TimeProvider clock,
    ILogger<NotificationDispatcher> logger)
{
    public async Task DispatchAsync(NotificationType type, Guid orderId, string? recipient, Func<string, EmailMessage> compose,
        MessageContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(recipient))
            // Published before the customer fields existed (ADR-0013): there is no one to write to, and retrying cannot help.
            throw new PoisonMessageException($"{type} for order {orderId} has no customer email.");

        var email = compose(recipient.Trim());
        var notification = await FindOrCreateAsync(type, orderId, email, ct);
        if (notification.Status == NotificationStatus.Sent)
        {
            logger.LogInformation("{Type} email for order {OrderId} was already sent; duplicate event ignored.", type, orderId);
            return;
        }

        try
        {
            await sender.SendAsync(email, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var final = context.Attempt >= rabbit.Value.MaxDeliveryAttempts;
            notification.MarkFailed(ex.Message, final);
            await db.SaveChangesAsync(CancellationToken.None);
            logger.LogWarning("Sending {Type} email for order {OrderId} failed (attempt {Attempt}): {Error}",
                type, orderId, context.Attempt, ex.Message);
            throw; // retried by the consumer, then dead-lettered
        }

        notification.MarkSent(Now());
        await db.SaveChangesAsync(CancellationToken.None); // the email is out: record it even if the consumer is stopping
        logger.LogInformation("Sent {Type} email for order {OrderId}.", type, orderId);
    }

    public async Task<IReadOnlyList<NotificationResponse>> ListForOrderAsync(Guid orderId, CancellationToken ct) =>
        (await db.Notifications.AsNoTracking()
            .Where(n => n.OrderId == orderId)
            .OrderBy(n => n.CreatedAt)
            .ToListAsync(ct))
        .Select(NotificationResponse.From).ToList();

    private async Task<Notification> FindOrCreateAsync(NotificationType type, Guid orderId, EmailMessage email, CancellationToken ct)
    {
        var existing = await db.Notifications.FirstOrDefaultAsync(n => n.OrderId == orderId && n.Type == type, ct);
        if (existing is not null) return existing;

        var created = Notification.Create(orderId, type, email.To, Truncate(email.Subject, Notification.SubjectMaxLength), Now());
        db.Notifications.Add(created);
        try
        {
            await db.SaveChangesAsync(ct);
            return created;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two copies of the event at the same moment: the other one created it.
            db.ChangeTracker.Clear();
            return await db.Notifications.FirstAsync(n => n.OrderId == orderId && n.Type == type, ct);
        }
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static string Truncate(string s, int max) => s.Length > max ? s[..max] : s;
}
