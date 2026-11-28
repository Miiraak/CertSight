using CertSight.Core.Monitoring;

namespace CertSight.Core.Tests.Monitoring;

public sealed class NotificationMessageTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TransientFailuresAreRetriedThenAbandonedAfterMaxAttempts()
    {
        var message = Create();
        for (var attempt = 1; attempt < NotificationMessage.MaxAttempts; attempt++)
        {
            message.MarkFailed(_now, NotificationFailure.ConnectionFailed);
            Assert.Equal(NotificationStatus.Retrying, message.Status);
        }

        message.MarkFailed(_now, NotificationFailure.Timeout);

        Assert.Equal(NotificationStatus.Abandoned, message.Status);
        Assert.Equal(_now, message.AbandonedAt);
        Assert.Equal(NotificationFailure.Timeout, message.LastFailure);
    }

    [Fact]
    public void PermanentFailureAbandonsImmediately()
    {
        var message = Create();

        message.MarkFailed(_now, NotificationFailure.RecipientRejected, permanent: true);

        Assert.Equal(NotificationStatus.Abandoned, message.Status);
        Assert.Equal(1, message.AttemptCount);
    }

    [Fact]
    public void SuccessClearsThePreviousFailure()
    {
        var message = Create();
        message.MarkFailed(_now, NotificationFailure.AuthenticationFailed);

        message.MarkSent(_now.AddMinutes(1));

        Assert.Equal(NotificationStatus.Sent, message.Status);
        Assert.Null(message.LastFailure);
        Assert.Equal(1, message.AttemptCount);
    }

    [Fact]
    public void SmtpSenderNameRejectsControlCharacters()
    {
        var settings = new SmtpSettings(Guid.NewGuid());

        Assert.Throws<ArgumentException>(() =>
            settings.Change("smtp.example.com", 587, SmtpSecurity.StartTls, "a@example.com", null, null, "Name\r\nBcc: x@example.com"));
        settings.Change("smtp.example.com", 587, SmtpSecurity.StartTls, "a@example.com", null, null, "  Supervision  ");
        Assert.Equal("Supervision", settings.SenderName);
    }

    private static NotificationMessage Create() =>
        new(Guid.NewGuid(), null, "recipient@example.com", "Subject", "Body", _now);
}
