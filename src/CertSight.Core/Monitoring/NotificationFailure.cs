namespace CertSight.Core.Monitoring;

/// <summary>Cause of a failed delivery attempt, stored without the server response so no address or secret is kept.</summary>
public enum NotificationFailure
{
    Unknown,
    SmtpNotConfigured,
    HostRejected,
    ConnectionFailed,
    TlsFailed,
    UnsupportedByServer,
    AuthenticationFailed,
    PasswordUnreadable,
    SenderRejected,
    RecipientRejected,
    MessageRejected,
    ProtocolError,
    Timeout,
}
