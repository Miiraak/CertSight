using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class DomainMonitor : ITenantOwned
{
    private DomainMonitor()
    {
    }

    public DomainMonitor(Guid mspAccountId, Guid monitoredDomainId, CheckKinds kind, int intervalMinutes, DateTimeOffset nextRunAt)
    {
        Id = Guid.CreateVersion7();
        MspAccountId = Validate.Id(mspAccountId);
        MonitoredDomainId = Validate.Id(monitoredDomainId);
        if (kind is not (CheckKinds.Ssl or CheckKinds.Dns or CheckKinds.Registration or CheckKinds.Http))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Kind = kind;
        ChangeInterval(intervalMinutes);
        NextRunAt = nextRunAt.ToUniversalTime();
        IsEnabled = true;
    }

    public Guid Id { get; private set; }

    public Guid MspAccountId { get; private set; }

    public Guid MonitoredDomainId { get; private set; }

    public CheckKinds Kind { get; private set; }

    public int IntervalMinutes { get; private set; }

    public bool IsEnabled { get; private set; }

    public DateTimeOffset NextRunAt { get; private set; }

    public Guid? LeaseId { get; private set; }

    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    public void ChangeInterval(int intervalMinutes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(intervalMinutes, MonitoringSettings.MinIntervalMinutes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(intervalMinutes, MonitoringSettings.MaxIntervalMinutes);
        IntervalMinutes = intervalMinutes;
    }

    public void ApplySettings(MonitoringSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.MspAccountId != MspAccountId)
        {
            throw new ArgumentException("Settings must belong to the monitor's account.", nameof(settings));
        }

        ChangeInterval(Kind == CheckKinds.Registration
            ? Math.Max(settings.CheckIntervalMinutes, (int)CheckPlanner.MinRegistrationInterval.TotalMinutes)
            : settings.CheckIntervalMinutes);
        IsEnabled = settings.EnabledKinds.HasFlag(Kind);
    }

    public void Enable() => IsEnabled = true;

    public void Disable() => IsEnabled = false;

    public void ScheduleAt(DateTimeOffset nextRunAt) => NextRunAt = nextRunAt.ToUniversalTime();

    public void SetLease(Guid leaseId, DateTimeOffset expiresAt)
    {
        LeaseId = Validate.Id(leaseId);
        LeaseExpiresAt = expiresAt.ToUniversalTime();
    }

    public void ClearLease()
    {
        LeaseId = null;
        LeaseExpiresAt = null;
    }
}
