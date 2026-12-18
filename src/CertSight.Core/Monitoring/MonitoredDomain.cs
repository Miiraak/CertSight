using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class MonitoredDomain : ITenantOwned
{
    public const int DefaultPort = 443;
    public const int HostnameMaxLength = HostnameValidator.MaxLength;

    public MonitoredDomain(Guid mspAccountId, Guid organizationId, string hostname, int port, string registrableDomain)
    {
        Id = Guid.CreateVersion7();
        MspAccountId = Validate.Id(mspAccountId);
        OrganizationId = Validate.Id(organizationId);
        Hostname = Validate.Text(hostname, HostnameMaxLength);
        Port = ValidatePort(port);
        RegistrableDomain = Validate.Text(registrableDomain, HostnameMaxLength);
        IsEnabled = true;
    }

    public Guid Id { get; private set; }

    public Guid MspAccountId { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>Host checked for SSL/TLS and DNS (e.g. <c>www.client.ch</c>).</summary>
    public string Hostname { get; private set; }

    public int Port { get; private set; }

    /// <summary>Domain checked for RDAP (e.g. <c>client.ch</c>), derived from the Public Suffix List.</summary>
    public string RegistrableDomain { get; private set; }

    public bool IsEnabled { get; private set; }

    public TlsMode TlsMode { get; private set; }

    /// <summary>Optional analyses of the account that are not run for this domain.</summary>
    public AnalysisOptions ExcludedAnalyses { get; private set; }

    /// <summary>Set when a user asks for an immediate check; the Worker runs it and clears the request.</summary>
    public DateTimeOffset? CheckRequestedAt { get; private set; }

    public void RequestCheck(DateTimeOffset now) => CheckRequestedAt ??= now;

    public void ClearCheckRequest() => CheckRequestedAt = null;

    public void ChangeAddress(string hostname, int port, string registrableDomain)
    {
        Hostname = Validate.Text(hostname, HostnameMaxLength);
        Port = ValidatePort(port);
        RegistrableDomain = Validate.Text(registrableDomain, HostnameMaxLength);
    }

    public void ChangeAnalyses(TlsMode tlsMode, AnalysisOptions excludedAnalyses)
    {
        if (!Enum.IsDefined(tlsMode))
        {
            throw new ArgumentOutOfRangeException(nameof(tlsMode));
        }

        TlsMode = tlsMode;
        ExcludedAnalyses = excludedAnalyses & AnalysisOptions.All;
    }

    /// <summary>Options of a check: the analyses enabled for the account minus those excluded for this domain.</summary>
    public SslCheckOptions SslOptions(AnalysisOptions accountAnalyses) => new(TlsMode, accountAnalyses & ~ExcludedAnalyses & AnalysisOptions.All);

    public void Enable() => IsEnabled = true;

    public void Disable() => IsEnabled = false;

    private static int ValidatePort(int port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        return port;
    }
}
