namespace CertSight.Infrastructure.Monitoring;

public sealed class MonitoringOptions
{
    public const string SectionName = "Monitoring";

    /// <summary>How often the Worker looks for due domains (and for checks requested by users).</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>How often the Worker reports that it is alive, also while a check cycle is running.</summary>
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan CheckTimeout { get; set; } = TimeSpan.FromSeconds(15);

    public string[] DnsServers { get; set; } = [];

    /// <summary>IANA file that lists the RDAP registry of each extension.</summary>
    public string RdapBootstrapUrl { get; set; } = "https://data.iana.org/rdap/dns.json";

    /// <summary>RDAP service used when the registry of an extension is unknown or does not answer (it redirects to the registry).</summary>
    public string RdapBaseUrl { get; set; } = "https://rdap.org/domain/";

    /// <summary>How long check history and resolved alerts are kept. <see cref="TimeSpan.Zero"/> keeps everything.</summary>
    public TimeSpan RetentionPeriod { get; set; } = TimeSpan.FromDays(90);

    public int MaxParallelChecks { get; set; } = 8;

    /// <summary>Allows private and reserved addresses. Only for tests and lab setups: it disables the SSRF guard.</summary>
    public bool AllowPrivateAddresses { get; set; }
}
