using NotificationService.Domain;

namespace NotificationService.UnitTests;

public class NotificationTests
{
    private static readonly DateTime T0 = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

    private static Notification New() =>
        Notification.Create(Guid.NewGuid(), NotificationType.OrderConfirmed, "alice@example.com", "Subject", T0);

    [Fact]
    public void A_new_notification_is_pending()
    {
        var n = New();
        Assert.Equal(NotificationStatus.Pending, n.Status);
        Assert.Equal(0, n.Attempts);
        Assert.Null(n.SentAt);
    }

    [Fact]
    public void Failures_count_attempts_and_only_the_final_one_marks_it_failed()
    {
        var n = New();

        n.MarkFailed("SMTP down", final: false);
        Assert.Equal(NotificationStatus.Pending, n.Status);
        Assert.Equal(1, n.Attempts);
        Assert.Equal("SMTP down", n.LastError);

        n.MarkFailed("SMTP still down", final: true);
        Assert.Equal(NotificationStatus.Failed, n.Status);
        Assert.Equal(2, n.Attempts);
    }

    [Fact]
    public void Sending_after_a_failure_clears_the_error()
    {
        var n = New();
        n.MarkFailed("SMTP down", final: false);

        n.MarkSent(T0.AddMinutes(1));

        Assert.Equal(NotificationStatus.Sent, n.Status);
        Assert.Equal(2, n.Attempts);
        Assert.Null(n.LastError);
        Assert.Equal(T0.AddMinutes(1), n.SentAt);
    }

    [Fact]
    public void Long_errors_are_cut_to_fit_the_column()
    {
        var n = New();
        n.MarkFailed(new string('x', Notification.ErrorMaxLength + 50), final: false);
        Assert.Equal(Notification.ErrorMaxLength, n.LastError!.Length);
    }
}
