using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class MonitoredDomain : ITenantOwned
{
    public const int DefaultPort = 443;
    public const int HostnameMaxLength = HostnameValidator.MaxLength;
    public const int MaxDkimSelectors = 10;
    public const int DkimSelectorMaxLength = 63;
    public const int HttpPathMaxLength = 200;
    public const int ExpectedKeywordMaxLength = 100;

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
        HttpPath = "/";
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

    /// <summary>Path requested by the website check, from the root (e.g. <c>/</c> or <c>/health</c>).</summary>
    public string HttpPath { get; private set; }

    /// <summary>Text the page must contain; <see langword="null"/> when the content is not checked.</summary>
    public string? ExpectedKeyword { get; private set; }

    /// <summary>The website check of the account is not run for this domain (e.g. a mail server).</summary>
    public bool HttpExcluded { get; private set; }

    /// <summary>Consecutive failed checks before an alert for this domain; <see langword="null"/> uses the account threshold.</summary>
    public int? FailureThreshold { get; private set; }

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

    /// <summary>
    /// The website check runs on HTTPS ports (443, 8443) of direct-TLS domains that do not exclude it: another port (IMAPS, SMTPS,
    /// LDAPS…) does not serve a website and would always fail.
    /// </summary>
    public bool HttpApplies => !HttpExcluded && TlsMode == TlsMode.Direct && Port is 443 or 8443;

    public void ChangeFailureThreshold(int? failureThreshold)
    {
        if (failureThreshold is < 1 or > AlertThresholds.MaxFailureThreshold)
        {
            throw new ArgumentOutOfRangeException(nameof(failureThreshold));
        }

        FailureThreshold = failureThreshold;
    }

    /// <summary>Thresholds of the account with the failure count of the domain when it has one.</summary>
    public AlertThresholds Thresholds(AlertThresholds accountThresholds)
    {
        ArgumentNullException.ThrowIfNull(accountThresholds);
        return FailureThreshold is { } failures ? accountThresholds with { FailureThreshold = failures } : accountThresholds;
    }

    public void ChangeHttp(string? path, string? expectedKeyword, bool excluded)
    {
        var normalizedPath = string.IsNullOrWhiteSpace(path) ? "/" : path.Trim();
        if (!IsValidHttpPath(normalizedPath))
        {
            throw new ArgumentException("Invalid HTTP path.", nameof(path));
        }

        var keyword = string.IsNullOrWhiteSpace(expectedKeyword) ? null : expectedKeyword.Trim();
        if (keyword is { Length: > ExpectedKeywordMaxLength })
        {
            throw new ArgumentException("Expected keyword too long.", nameof(expectedKeyword));
        }

        HttpPath = normalizedPath;
        ExpectedKeyword = keyword;
        HttpExcluded = excluded;
    }

    /// <summary>Absolute path with an optional query: printable ASCII without spaces or fragment.</summary>
    public static bool IsValidHttpPath(string path) =>
        path.Length is > 0 and <= HttpPathMaxLength && path[0] == '/' && !path.StartsWith("//", StringComparison.Ordinal)
        && path.All(c => c is > ' ' and < (char)127 and not '#' and not '\\');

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
