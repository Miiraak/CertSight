namespace CertSight.Core.Monitoring;

/// <summary>
/// Optional analyses that open extra outbound connections. Disabled by default: an MSP account enables them
/// (<see cref="MonitoringSettings.Analyses"/>) and a domain can exclude them (<see cref="MonitoredDomain.ExcludedAnalyses"/>).
/// </summary>
[Flags]
public enum AnalysisOptions
{
    None = 0,

    /// <summary>Checks the certificate on every A/AAAA address of the host instead of the first one.</summary>
    SslAllAddresses = 1,

    /// <summary>Tests whether the server still accepts TLS 1.0 and TLS 1.1 (two extra handshakes).</summary>
    SslLegacyProtocols = 2,

    /// <summary>Queries every authoritative server of the zone directly (SOA serial, lame delegation).</summary>
    DnsAuthoritative = 4,

    /// <summary>Queries WHOIS (port 43) for the extensions that have no RDAP registry.</summary>
    RegistrationWhois = 8,

    Ssl = SslAllAddresses | SslLegacyProtocols,
    Dns = DnsAuthoritative,
    Registration = RegistrationWhois,
    All = Ssl | Dns | Registration,
}

/// <summary>How the TLS session is opened on the monitored port.</summary>
public enum TlsMode
{
    /// <summary>TLS from the first byte (HTTPS, SMTPS, IMAPS…).</summary>
    Direct,

    /// <summary>SMTP session upgraded with <c>STARTTLS</c> (ports 25 and 587).</summary>
    SmtpStartTls,
}

/// <summary>Analyses requested for one check of a domain.</summary>
public sealed record SslCheckOptions(TlsMode Mode = TlsMode.Direct, AnalysisOptions Analyses = AnalysisOptions.None)
{
    public static SslCheckOptions Default { get; } = new();
}
