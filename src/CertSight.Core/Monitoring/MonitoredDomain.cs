using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class MonitoredDomain : ITenantOwned
{
    public const int DefaultPort = 443;
    public const int HostnameMaxLength = HostnameValidator.MaxLength;
    public const int MaxDkimSelectors = 10;
    public const int DkimSelectorMaxLength = 63;

    public MonitoredDomain(Guid mspAccountId, Guid organizationId, string hostname, int port, string registrableDomain)
    {
        Id = Guid.CreateVersion7();
        MspAccountId = Validate.Id(mspAccountId);
        OrganizationId = Validate.Id(organizationId);
        Hostname = Validate.Text(hostname, HostnameMaxLength);
        Port = ValidatePort(port);
        RegistrableDomain = Validate.Text(registrableDomain, HostnameMaxLength);
        IsEnabled = true;
        DkimSelectors = [];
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

    /// <summary>DKIM selectors checked under <c>selector._domainkey</c> of the registrable domain.</summary>
    public string[] DkimSelectors { get; private set; }

    /// <summary>A and AAAA changes are not reported (CDN or load balancer rotating its addresses).</summary>
    public bool IgnoreAddressChanges { get; private set; }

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

    public void ChangeAnalyses(
        TlsMode tlsMode, AnalysisOptions excludedAnalyses, IEnumerable<string>? dkimSelectors = null, bool ignoreAddressChanges = false)
    {
        if (!Enum.IsDefined(tlsMode))
        {
            throw new ArgumentOutOfRangeException(nameof(tlsMode));
        }

        var selectors = (dkimSelectors ?? []).Select(s => s.Trim().ToLowerInvariant()).Where(s => s.Length > 0).Distinct().ToArray();
        if (selectors.Length > MaxDkimSelectors || !selectors.All(IsValidDkimSelector))
        {
            throw new ArgumentException("Invalid DKIM selectors.", nameof(dkimSelectors));
        }

        TlsMode = tlsMode;
        ExcludedAnalyses = excludedAnalyses & AnalysisOptions.All;
        DkimSelectors = selectors;
        IgnoreAddressChanges = ignoreAddressChanges;
    }

    /// <summary>One or more DNS labels (letters, digits, hyphens, underscores), as used by DKIM selectors.</summary>
    public static bool IsValidDkimSelector(string selector) =>
        selector.Length is > 0 and <= DkimSelectorMaxLength
        && selector.Split('.').All(label => label.Length > 0 && label.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));

    public DnsCheckOptions DnsOptions(AnalysisOptions accountAnalyses) => new(accountAnalyses & ~ExcludedAnalyses & AnalysisOptions.Dns, DkimSelectors);

    /// <summary>Options of a check: the analyses enabled for the account minus those excluded for this domain.</summary>
    public SslCheckOptions SslOptions(AnalysisOptions accountAnalyses) => new(TlsMode, accountAnalyses & ~ExcludedAnalyses & AnalysisOptions.Ssl);

    public AnalysisOptions RegistrationOptions(AnalysisOptions accountAnalyses) => accountAnalyses & ~ExcludedAnalyses & AnalysisOptions.Registration;

    public void Enable() => IsEnabled = true;

    public void Disable() => IsEnabled = false;

    private static int ValidatePort(int port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        return port;
    }
}
