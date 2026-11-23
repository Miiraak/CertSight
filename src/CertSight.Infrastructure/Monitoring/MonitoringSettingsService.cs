using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Monitoring;

public sealed record MonitoringSettingsValues(int CheckIntervalMinutes, bool SslEnabled, bool DnsEnabled, bool RegistrationEnabled);

/// <summary>Monitoring settings and on-demand check requests of the current tenant.</summary>
public sealed class MonitoringSettingsService(CertSightDbContext dbContext, ITenantContext tenant, TimeProvider timeProvider)
{
    /// <summary>Settings of the account, or the defaults if none were saved yet.</summary>
    public async Task<MonitoringSettingsValues> GetAsync(CancellationToken cancellationToken)
    {
        var settings = await dbContext.MonitoringSettings.SingleOrDefaultAsync(cancellationToken)
            ?? new MonitoringSettings(RequireAccount());
        return new(settings.CheckIntervalMinutes, settings.SslEnabled, settings.DnsEnabled, settings.RegistrationEnabled);
    }

    public async Task SaveAsync(MonitoringSettingsValues values, CancellationToken cancellationToken)
    {
        var settings = await dbContext.MonitoringSettings.SingleOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = new MonitoringSettings(RequireAccount());
            dbContext.MonitoringSettings.Add(settings);
        }

        settings.Change(values.CheckIntervalMinutes, values.SslEnabled, values.DnsEnabled, values.RegistrationEnabled);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Asks the Worker to check every enabled domain of the current tenant as soon as possible.</summary>
    /// <returns>Number of domains queued.</returns>
    public async Task<int> RequestAllChecksAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var domains = await dbContext.MonitoredDomains.Where(d => d.IsEnabled).ToListAsync(cancellationToken);
        domains.ForEach(d => d.RequestCheck(now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return domains.Count;
    }

    /// <returns><see langword="false"/> if the domain is not visible to the current tenant.</returns>
    public async Task<bool> RequestCheckAsync(Guid domainId, CancellationToken cancellationToken)
    {
        var domain = await dbContext.MonitoredDomains.SingleOrDefaultAsync(d => d.Id == domainId, cancellationToken);
        if (domain is null)
        {
            return false;
        }

        domain.RequestCheck(timeProvider.GetUtcNow());
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private Guid RequireAccount() =>
        tenant.MspAccountId ?? throw new InvalidOperationException("Settings can only be read for a tenant.");
}
