using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public enum SmtpSecurity
{
    None,
    StartTls,
    Tls,
}

public sealed class SmtpSettings : ITenantOwned
{
    public const int HostMaxLength = 253;
    public const int UsernameMaxLength = 254;
    public const int ProtectedPasswordMaxLength = 4096;
    public const int SenderNameMaxLength = 100;
    public const string DefaultSenderName = "CertSight";

    private SmtpSettings()
    {
        Host = "";
        Sender = "";
    }

    public SmtpSettings(Guid mspAccountId) : this() => MspAccountId = Validate.Id(mspAccountId);

    public Guid MspAccountId { get; private set; }

    public string Host { get; private set; }

    public int Port { get; private set; }

    public SmtpSecurity Security { get; private set; }

    public string Sender { get; private set; }

    public string? SenderName { get; private set; }

    public string? Username { get; private set; }

    public string? ProtectedPassword { get; private set; }

    public void Change(
        string host, int port, SmtpSecurity security, string sender, string? username, string? protectedPassword, string? senderName = null)
    {
        host = Validate.Text(host, HostMaxLength);
        sender = Validate.Text(sender, EmailAddressValidator.MaxLength);
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown || host.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException("Invalid SMTP host.", nameof(host));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        if (security is not (SmtpSecurity.None or SmtpSecurity.StartTls or SmtpSecurity.Tls))
        {
            throw new ArgumentOutOfRangeException(nameof(security));
        }

        if (!EmailAddressValidator.IsValid(sender))
        {
            throw new ArgumentException("Invalid sender address.", nameof(sender));
        }

        senderName = string.IsNullOrWhiteSpace(senderName) ? null : Validate.Text(senderName, SenderNameMaxLength);
        if (senderName is not null && senderName.Any(char.IsControl))
        {
            throw new ArgumentException("Invalid sender name.", nameof(senderName));
        }

        username = string.IsNullOrWhiteSpace(username) ? null : Validate.Text(username, UsernameMaxLength);
        if (username is null && protectedPassword is not null || username is not null && string.IsNullOrEmpty(protectedPassword))
        {
            throw new ArgumentException("SMTP username and password must be supplied together.", nameof(username));
        }

        if (protectedPassword is not null)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(protectedPassword.Length, ProtectedPasswordMaxLength);
        }

        Host = host;
        Port = port;
        Security = security;
        Sender = sender;
        SenderName = senderName;
        Username = username;
        ProtectedPassword = protectedPassword;
    }
}
