using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Monitoring;

public sealed record MonitoringSettingsValues(
    int CheckIntervalMinutes, bool SslEnabled, bool DnsEnabled, bool RegistrationEnabled, AnalysisOptions Analyses = AnalysisOptions.None,
    bool HttpEnabled = false, AlertThresholds? Thresholds = null)
{
    public CheckKinds EnabledKinds =>
        (SslEnabled ? CheckKinds.Ssl : 0) | (DnsEnabled ? CheckKinds.Dns : 0) | (RegistrationEnabled ? CheckKinds.Registration : 0)
        | (HttpEnabled ? CheckKinds.Http : 0);
}

public sealed record MonitoringFeatureValues(bool NotificationsEnabled, TimeSpan? RetentionPeriodOverride);

/// <summary>Monitoring settings of the current tenant.</summary>
public sealed partial class MonitoringSettingsService(
    CertSightDbContext dbContext, ITenantContext tenant, TimeProvider timeProvider, ILogger<MonitoringSettingsService> logger)
{
    /// <summary>Settings of the account, or the defaults if none were saved yet.</summary>
    public async Task<MonitoringSettingsValues> GetAsync(CancellationToken cancellationToken)
    {
        var settings = await dbContext.MonitoringSettings.SingleOrDefaultAsync(cancellationToken)
            ?? new MonitoringSettings(RequireAccount());
        return new(
            settings.CheckIntervalMinutes, settings.SslEnabled, settings.DnsEnabled, settings.RegistrationEnabled, settings.Analyses,
            settings.HttpEnabled, settings.Thresholds);
    }

    public async Task<MonitoringFeatureValues> GetFeaturesAsync(CancellationToken cancellationToken)
    {
        var settings = await dbContext.MonitoringSettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return new(settings?.NotificationsEnabledOverride ?? true, settings?.RetentionPeriodOverride);
    }

    public async Task SaveFeaturesAsync(MonitoringFeatureValues values, CancellationToken cancellationToken)
    {
        var accountId = RequireAccount();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await MspAccountLock.AcquireAsync(dbContext, accountId, cancellationToken);
        var settings = await dbContext.MonitoringSettings.SingleOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = new MonitoringSettings(accountId);
            dbContext.MonitoringSettings.Add(settings);
        }

        settings.ChangeFeatures(values.NotificationsEnabled, values.RetentionPeriodOverride);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogFeaturesSaved(logger, values.NotificationsEnabled, values.RetentionPeriodOverride, tenant.UserId, accountId);
    }

    public async Task SaveAsync(MonitoringSettingsValues values, CancellationToken cancellationToken)
    {
        var accountId = RequireAccount();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await MspAccountLock.AcquireAsync(dbContext, accountId, cancellationToken);
        var settings = await dbContext.MonitoringSettings.SingleOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = new MonitoringSettings(accountId);
            dbContext.MonitoringSettings.Add(settings);
        }

        settings.Change(
            values.CheckIntervalMinutes, values.SslEnabled, values.DnsEnabled, values.RegistrationEnabled, values.Analyses, values.HttpEnabled);
        if (values.Thresholds is { } thresholds)
        {
            settings.ChangeThresholds(thresholds);
        }

        var monitors = await dbContext.DomainMonitors.FromSqlInterpolated($"""
            SELECT * FROM "DomainMonitors"
            WHERE "MspAccountId" = {accountId}
            ORDER BY "Id" FOR UPDATE
            """).ToListAsync(cancellationToken);
        var sslChecks = await dbContext.SslCertificateSnapshots.GroupBy(s => s.MonitoredDomainId)
            .Select(g => new { DomainId = g.Key, CheckedAt = g.Max(s => s.CheckedAt) })
            .ToDictionaryAsync(x => x.DomainId, x => x.CheckedAt, cancellationToken);
        var dnsChecks = await dbContext.DnsRecordSnapshots.GroupBy(s => s.MonitoredDomainId)
            .Select(g => new { DomainId = g.Key, CheckedAt = g.Max(s => s.CheckedAt) })
            .ToDictionaryAsync(x => x.DomainId, x => x.CheckedAt, cancellationToken);
        var registrationChecks = await dbContext.DomainRegistrationSnapshots.GroupBy(s => s.MonitoredDomainId)
            .Select(g => new { DomainId = g.Key, CheckedAt = g.Max(s => s.CheckedAt) })
            .ToDictionaryAsync(x => x.DomainId, x => x.CheckedAt, cancellationToken);
        var httpChecks = await dbContext.HttpCheckSnapshots.GroupBy(s => s.MonitoredDomainId)
            .Select(g => new { DomainId = g.Key, CheckedAt = g.Max(s => s.CheckedAt) })
            .ToDictionaryAsync(x => x.DomainId, x => x.CheckedAt, cancellationToken);
        var now = timeProvider.GetUtcNow();
        foreach (var monitor in monitors)
        {
            monitor.ApplySettings(settings);
            var checks = monitor.Kind switch
            {
                CheckKinds.Ssl => sslChecks,
                CheckKinds.Dns => dnsChecks,
                CheckKinds.Registration => registrationChecks,
                CheckKinds.Http => httpChecks,
                _ => throw new InvalidOperationException("Unsupported monitor kind."),
            };
            monitor.ScheduleAt(checks.TryGetValue(monitor.MonitoredDomainId, out var checkedAt)
                ? checkedAt.AddMinutes(monitor.IntervalMinutes)
                : now);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogSaved(logger, values.CheckIntervalMinutes, values.EnabledKinds, values.Analyses, tenant.UserId, settings.MspAccountId);
    }

    private Guid RequireAccount() =>
        tenant.MspAccountId ?? throw new InvalidOperationException("Settings can only be read for a tenant.");

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Monitoring settings saved (every {IntervalMinutes} min, checks {Kinds}, analyses {Analyses}) by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogSaved(
        ILogger logger, int intervalMinutes, CheckKinds kinds, AnalysisOptions analyses, Guid? actorId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Monitoring features saved (notifications {NotificationsEnabled}, retention {RetentionPeriod}) by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogFeaturesSaved(ILogger logger, bool notificationsEnabled, TimeSpan? retentionPeriod, Guid? actorId, Guid mspAccountId);
}
