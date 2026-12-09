using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using CertSight.Core.Monitoring;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Text;

namespace CertSight.Infrastructure.Monitoring;

public interface ISmtpClientFactory
{
    SmtpClient Create();
}

public sealed class SmtpClientFactory : ISmtpClientFactory
{
    public SmtpClient Create() => new();
}

/// <summary>A delivery attempt that failed for a known reason; never carries the server response.</summary>
public sealed class SmtpDeliveryException(NotificationFailure failure, Exception innerException)
    : Exception($"SMTP delivery failed: {failure}.", innerException)
{
    public NotificationFailure Failure { get; } = failure;
}

public sealed class SmtpTransport(
    ISmtpClientFactory clientFactory, IDataProtectionProvider protectionProvider, IOptions<MonitoringOptions> options,
    ServerNetworkPolicy? networkPolicy = null)
{
    public async Task SendAsync(SmtpSettings settings, NotificationMessage notification, CancellationToken cancellationToken)
    {
        var allowPrivate = networkPolicy is null
            ? options.Value.AllowPrivateAddresses
            : await networkPolicy.AllowsPrivateAddressesAsync(cancellationToken);
        IPAddress address;
        try
        {
            address = await NetworkGuard.ResolveAsync(settings.Host, allowPrivate, cancellationToken);
        }
        catch (InvalidOperationException ex)
        {
            throw new SmtpDeliveryException(NotificationFailure.HostRejected, ex);
        }

        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(new IPEndPoint(address, settings.Port), cancellationToken);
        using var client = clientFactory.Create();
        var security = settings.Security switch
        {
            SmtpSecurity.None => SecureSocketOptions.None,
            SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
            SmtpSecurity.Tls => SecureSocketOptions.SslOnConnect,
            _ => throw new InvalidOperationException("Unsupported SMTP security mode."),
        };
        await client.ConnectAsync(socket, settings.Host, settings.Port, security, cancellationToken);
        if (settings.Username is not null && settings.ProtectedPassword is not null)
        {
            var password = protectionProvider.CreateProtector(SmtpSettingsService.PasswordPurpose).Unprotect(settings.ProtectedPassword);
            await client.AuthenticateAsync(settings.Username, password, cancellationToken);
        }

        await client.SendAsync(new SmtpSendRequest(CreateMessage(settings, notification)), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    public static MimeMessage CreateMessage(SmtpSettings settings, NotificationMessage notification)
    {
        var sender = MailboxAddress.Parse(settings.Sender);
        sender.Name = settings.SenderName ?? SmtpSettings.DefaultSenderName;
        var message = new MimeMessage();
        message.From.Add(sender);
        message.To.Add(MailboxAddress.Parse(notification.Recipient));
        message.Subject = notification.Subject;
        // Stable across retries so that receiving servers can drop duplicates (docs/architecture.md §7).
        message.MessageId = $"{notification.Id:N}@{sender.Domain}";
        message.Date = notification.CreatedAt;
        // RFC 3834: automated message, no vacation or out-of-office replies.
        message.Headers.Add("Auto-Submitted", "auto-generated");
        message.Headers.Add("X-Auto-Response-Suppress", "All");
        var body = new TextPart(TextFormat.Plain);
        body.SetText(Encoding.UTF8, notification.Body);
        message.Body = body;
        return message;
    }

    /// <summary>Maps a delivery error to its cause; <c>Permanent</c> when retrying cannot succeed without a change of recipient or content.</summary>
    public static (NotificationFailure Failure, bool Permanent) Classify(Exception exception) => exception switch
    {
        SmtpDeliveryException delivery => (delivery.Failure, false),
        SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted } command =>
            (NotificationFailure.RecipientRejected, (int)command.StatusCode >= 500),
        SmtpCommandException { ErrorCode: SmtpErrorCode.MessageNotAccepted } command =>
            (NotificationFailure.MessageRejected, (int)command.StatusCode >= 500),
        SmtpCommandException { ErrorCode: SmtpErrorCode.SenderNotAccepted } => (NotificationFailure.SenderRejected, false),
        SmtpCommandException or SmtpProtocolException => (NotificationFailure.ProtocolError, false),
        MailKit.Security.AuthenticationException => (NotificationFailure.AuthenticationFailed, false),
        SslHandshakeException or System.Security.Authentication.AuthenticationException => (NotificationFailure.TlsFailed, false),
        CryptographicException => (NotificationFailure.PasswordUnreadable, false),
        NotSupportedException => (NotificationFailure.UnsupportedByServer, false),
        SocketException or IOException or ServiceNotConnectedException => (NotificationFailure.ConnectionFailed, false),
        OperationCanceledException or TimeoutException => (NotificationFailure.Timeout, false),
        _ => (NotificationFailure.Unknown, false),
    };
}
