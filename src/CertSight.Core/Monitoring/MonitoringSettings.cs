using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

/// <summary>Monitoring settings of an MSP account (one per account).</summary>
public sealed class MonitoringSettings : ITenantOwned
{
    public const int DefaultIntervalMinutes = 360;
    public const int MinIntervalMinutes = 15;
    public const int MaxIntervalMinutes = 10080;
    public const int MaxRetentionDays = 36500;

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
        ExpirationNoticeDays = AlertThresholds.Default.NoticeDays;
        ExpirationWarningDays = AlertThresholds.Default.WarningDays;
        ExpirationCriticalDays = AlertThresholds.Default.CriticalDays;
        FailureThreshold = AlertThresholds.Default.FailureThreshold;
    }

    public Guid MspAccountId { get; private set; }

    /// <summary>Delay between two automatic checks of a domain.</summary>
    public int CheckIntervalMinutes { get; private set; }

    public bool SslEnabled { get; private set; }

    public bool DnsEnabled { get; private set; }

    public bool RegistrationEnabled { get; private set; }

    /// <summary>Website check; disabled by default because it opens HTTP connections to the monitored hosts.</summary>
    public bool HttpEnabled { get; private set; }

    /// <summary>Optional analyses enabled for the account; none by default because they open extra outbound connections.</summary>
    public AnalysisOptions Analyses { get; private set; }

    public bool? NotificationsEnabledOverride { get; private set; }

    public TimeSpan? RetentionPeriodOverride { get; private set; }

    public int ExpirationNoticeDays { get; private set; }

    public int ExpirationWarningDays { get; private set; }

    public int ExpirationCriticalDays { get; private set; }

    /// <summary>Consecutive failed checks before an alert.</summary>
    public int FailureThreshold { get; private set; }

    public AlertThresholds Thresholds => new(ExpirationNoticeDays, ExpirationWarningDays, ExpirationCriticalDays, FailureThreshold);

    public TimeSpan CheckInterval => TimeSpan.FromMinutes(CheckIntervalMinutes);

    public CheckKinds EnabledKinds =>
        (SslEnabled ? CheckKinds.Ssl : 0) | (DnsEnabled ? CheckKinds.Dns : 0) | (RegistrationEnabled ? CheckKinds.Registration : 0)
        | (HttpEnabled ? CheckKinds.Http : 0);

    public void Change(
        int checkIntervalMinutes, bool sslEnabled, bool dnsEnabled, bool registrationEnabled, AnalysisOptions analyses = AnalysisOptions.None,
        bool httpEnabled = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(checkIntervalMinutes, MinIntervalMinutes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(checkIntervalMinutes, MaxIntervalMinutes);
        CheckIntervalMinutes = checkIntervalMinutes;
        SslEnabled = sslEnabled;
        DnsEnabled = dnsEnabled;
        RegistrationEnabled = registrationEnabled;
        HttpEnabled = httpEnabled;
        Analyses = analyses & AnalysisOptions.All;
    }

    public void ChangeThresholds(AlertThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        if (!thresholds.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(thresholds));
        }

        ExpirationNoticeDays = thresholds.NoticeDays;
        ExpirationWarningDays = thresholds.WarningDays;
        ExpirationCriticalDays = thresholds.CriticalDays;
        FailureThreshold = thresholds.FailureThreshold;
    }

    public void ChangeFeatures(bool notificationsEnabled, TimeSpan? retentionPeriod)
    {
        if (retentionPeriod is { } period)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(period, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(period, TimeSpan.FromDays(MaxRetentionDays));
        }
        NotificationsEnabledOverride = notificationsEnabled;
        RetentionPeriodOverride = retentionPeriod;
    }
}
