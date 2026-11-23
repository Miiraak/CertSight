namespace CertSight.Infrastructure.Monitoring;

public sealed class MonitoringOptions
{
    public const string SectionName = "Monitoring";

    /// <summary>How often the Worker looks for due domains.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(1);

    public TimeSpan CheckTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>IANA file that lists the RDAP registry of each extension.</summary>
    public string RdapBootstrapUrl { get; set; } = "https://data.iana.org/rdap/dns.json";

    /// <summary>RDAP service used when the registry of an extension is unknown or does not answer (it redirects to the registry).</summary>
    public string RdapBaseUrl { get; set; } = "https://rdap.org/domain/";

    public int MaxParallelChecks { get; set; } = 4;

    /// <summary>Allows private and reserved addresses. Only for tests and lab setups: it disables the SSRF guard.</summary>
    public bool AllowPrivateAddresses { get; set; }
}
