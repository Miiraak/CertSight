using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Monitoring;

public sealed record MonitoringSettingsValues(int CheckIntervalMinutes, bool SslEnabled, bool DnsEnabled, bool RegistrationEnabled)
{
    public CheckKinds EnabledKinds =>
        (SslEnabled ? CheckKinds.Ssl : 0) | (DnsEnabled ? CheckKinds.Dns : 0) | (RegistrationEnabled ? CheckKinds.Registration : 0);
}

/// <summary>Monitoring settings of the current tenant.</summary>
public sealed class MonitoringSettingsService(CertSightDbContext dbContext, ITenantContext tenant)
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

    private Guid RequireAccount() =>
        tenant.MspAccountId ?? throw new InvalidOperationException("Settings can only be read for a tenant.");
}
