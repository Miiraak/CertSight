using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

/// <summary>Monitoring settings of an MSP account (one per account).</summary>
public sealed class MonitoringSettings : ITenantOwned
{
    public const int DefaultIntervalMinutes = 360;
    public const int MinIntervalMinutes = 15;
    public const int MaxIntervalMinutes = 10080;

    private MonitoringSettings()
    {
    }

    public MonitoringSettings(Guid mspAccountId)
    {
        MspAccountId = Validate.Id(mspAccountId);
        CheckIntervalMinutes = DefaultIntervalMinutes;
        SslEnabled = true;
        DnsEnabled = true;
        RegistrationEnabled = true;
    }

    public Guid MspAccountId { get; private set; }

    /// <summary>Delay between two automatic checks of a domain.</summary>
    public int CheckIntervalMinutes { get; private set; }

    public bool SslEnabled { get; private set; }

    public bool DnsEnabled { get; private set; }

    public bool RegistrationEnabled { get; private set; }

    public TimeSpan CheckInterval => TimeSpan.FromMinutes(CheckIntervalMinutes);

    public CheckKinds EnabledKinds =>
        (SslEnabled ? CheckKinds.Ssl : 0) | (DnsEnabled ? CheckKinds.Dns : 0) | (RegistrationEnabled ? CheckKinds.Registration : 0);

    public void Change(int checkIntervalMinutes, bool sslEnabled, bool dnsEnabled, bool registrationEnabled)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(checkIntervalMinutes, MinIntervalMinutes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(checkIntervalMinutes, MaxIntervalMinutes);
        CheckIntervalMinutes = checkIntervalMinutes;
        SslEnabled = sslEnabled;
        DnsEnabled = dnsEnabled;
        RegistrationEnabled = registrationEnabled;
    }
}
