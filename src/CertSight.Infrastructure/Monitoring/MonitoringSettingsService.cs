using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Monitoring;

public sealed record MonitoringSettingsValues(int CheckIntervalMinutes, bool SslEnabled, bool DnsEnabled, bool RegistrationEnabled)
{
    public CheckKinds EnabledKinds =>
        (SslEnabled ? CheckKinds.Ssl : 0) | (DnsEnabled ? CheckKinds.Dns : 0) | (RegistrationEnabled ? CheckKinds.Registration : 0);
}

/// <summary>Monitoring settings of the current tenant.</summary>
public sealed partial class MonitoringSettingsService(
    CertSightDbContext dbContext, ITenantContext tenant, ILogger<MonitoringSettingsService> logger)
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
        LogSaved(logger, values.CheckIntervalMinutes, values.EnabledKinds, tenant.UserId, settings.MspAccountId);
    }

    private Guid RequireAccount() =>
        tenant.MspAccountId ?? throw new InvalidOperationException("Settings can only be read for a tenant.");

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Monitoring settings saved (every {IntervalMinutes} min, checks {Kinds}) by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogSaved(ILogger logger, int intervalMinutes, CheckKinds kinds, Guid? actorId, Guid mspAccountId);
}
