using System.Net;
using System.Net.Sockets;
using CertSight.Core.Monitoring;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using MimeKit;

namespace CertSight.Infrastructure.Monitoring;

public interface ISmtpClientFactory
{
    SmtpClient Create();
}

public sealed class SmtpClientFactory : ISmtpClientFactory
{
    public SmtpClient Create() => new();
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
        var address = await NetworkGuard.ResolveAsync(settings.Host, allowPrivate, cancellationToken);
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(new IPEndPoint(address, settings.Port), cancellationToken);
        using var client = clientFactory.Create();
        var security = settings.Security switch
        {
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

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(settings.Sender));
        message.To.Add(MailboxAddress.Parse(notification.Recipient));
        message.Subject = notification.Subject;
        message.MessageId = $"{notification.Id:N}@certsight";
        message.Body = new TextPart("plain") { Text = notification.Body };
        await client.SendAsync(new SmtpSendRequest(message), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
