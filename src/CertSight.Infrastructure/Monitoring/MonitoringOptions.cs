namespace CertSight.Infrastructure.Monitoring;

public sealed class MonitoringOptions
{
    public const string SectionName = "Monitoring";

    /// <summary>Delay between two automatic checks of a domain.</summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromHours(6);

    /// <summary>How often the Worker looks for due domains.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(1);

    public TimeSpan CheckTimeout { get; set; } = TimeSpan.FromSeconds(15);

    public int MaxParallelChecks { get; set; } = 4;

    /// <summary>Allows private and reserved addresses. Only for tests and lab setups: it disables the SSRF guard.</summary>
    public bool AllowPrivateAddresses { get; set; }
}
