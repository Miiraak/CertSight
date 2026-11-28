using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;
using MailKit.Net.Smtp;
using MimeKit;

namespace CertSight.Infrastructure.Tests.Monitoring;

public sealed class SmtpTransportTests
{
    [Fact]
    public void MessageIdentifiesAnAutomatedSenderAndStaysStableAcrossAttempts()
    {
        var settings = new SmtpSettings(Guid.NewGuid());
        settings.Change("smtp.example.com", 587, SmtpSecurity.StartTls, "alerts@msp.example", null, null, "Supervision MSP");
        var notification = new NotificationMessage(
            settings.MspAccountId, null, "client@example.com", "Sujet accentué", "Corps é", DateTimeOffset.UtcNow);

        var message = SmtpTransport.CreateMessage(settings, notification);

        var from = Assert.IsType<MailboxAddress>(Assert.Single(message.From));
        Assert.Equal("Supervision MSP", from.Name);
        Assert.Equal($"{notification.Id:N}@msp.example", message.MessageId);
        Assert.Equal(message.MessageId, SmtpTransport.CreateMessage(settings, notification).MessageId);
        Assert.Equal("auto-generated", message.Headers["Auto-Submitted"]);
        Assert.Equal("Corps é", Assert.IsType<TextPart>(message.Body).Text);
    }

    [Fact]
    public void DefaultSenderNameIsCertSight()
    {
        var settings = new SmtpSettings(Guid.NewGuid());
        settings.Change("smtp.example.com", 587, SmtpSecurity.StartTls, "alerts@msp.example", null, null);
        var notification = new NotificationMessage(settings.MspAccountId, null, "client@example.com", "S", "B", DateTimeOffset.UtcNow);

        Assert.Equal("CertSight", ((MailboxAddress)SmtpTransport.CreateMessage(settings, notification).From[0]).Name);
    }

    [Theory]
    [InlineData(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, NotificationFailure.RecipientRejected, true)]
    [InlineData(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxBusy, NotificationFailure.RecipientRejected, false)]
    [InlineData(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.TransactionFailed, NotificationFailure.MessageRejected, true)]
    [InlineData(SmtpErrorCode.SenderNotAccepted, SmtpStatusCode.MailboxUnavailable, NotificationFailure.SenderRejected, false)]
    [InlineData(SmtpErrorCode.UnexpectedStatusCode, SmtpStatusCode.ServiceNotAvailable, NotificationFailure.ProtocolError, false)]
    public void CommandErrorsAreClassified(SmtpErrorCode code, SmtpStatusCode status, NotificationFailure expected, bool permanent)
    {
        Assert.Equal((expected, permanent), SmtpTransport.Classify(new SmtpCommandException(code, status, "rejected")));
    }

    [Fact]
    public void TransportErrorsAreClassified()
    {
        Assert.Equal(NotificationFailure.AuthenticationFailed,
            SmtpTransport.Classify(new MailKit.Security.AuthenticationException()).Failure);
        Assert.Equal(NotificationFailure.TlsFailed, SmtpTransport.Classify(new MailKit.Security.SslHandshakeException()).Failure);
        Assert.Equal(NotificationFailure.PasswordUnreadable,
            SmtpTransport.Classify(new System.Security.Cryptography.CryptographicException()).Failure);
        Assert.Equal(NotificationFailure.ConnectionFailed, SmtpTransport.Classify(new System.Net.Sockets.SocketException()).Failure);
        Assert.Equal(NotificationFailure.Timeout, SmtpTransport.Classify(new OperationCanceledException()).Failure);
        Assert.Equal(NotificationFailure.HostRejected,
            SmtpTransport.Classify(new SmtpDeliveryException(NotificationFailure.HostRejected, new InvalidOperationException())).Failure);
    }
}
