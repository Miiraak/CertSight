using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Deletes check history older than <see cref="MonitoringOptions.RetentionPeriod"/> for the current tenant.
/// The latest snapshot of each domain is always kept: it gives the current status.
/// </summary>
public sealed class RetentionService(CertSightDbContext dbContext, IOptions<MonitoringOptions> options, TimeProvider timeProvider)
{
    /// <returns>Number of rows deleted.</returns>
    public async Task<int> PruneAsync(CancellationToken cancellationToken)
    {
        var retention = (await dbContext.MonitoringSettings.AsNoTracking()
            .Select(s => s.RetentionPeriodOverride)
            .SingleOrDefaultAsync(cancellationToken)) ?? options.Value.RetentionPeriod;
        if (retention <= TimeSpan.Zero)
        {
            return 0;
        }

        var cutoff = timeProvider.GetUtcNow() - retention;
        var deleted = await dbContext.SslCertificateSnapshots
            .Where(s => s.CheckedAt < cutoff
                && dbContext.SslCertificateSnapshots.Any(n => n.MonitoredDomainId == s.MonitoredDomainId && n.CheckedAt > s.CheckedAt))
            .ExecuteDeleteAsync(cancellationToken);
        deleted += await dbContext.DnsRecordSnapshots
            .Where(s => s.CheckedAt < cutoff
                && dbContext.DnsRecordSnapshots.Any(n => n.MonitoredDomainId == s.MonitoredDomainId && n.CheckedAt > s.CheckedAt))
            .ExecuteDeleteAsync(cancellationToken);
        deleted += await dbContext.DomainRegistrationSnapshots
            .Where(s => s.CheckedAt < cutoff
                && dbContext.DomainRegistrationSnapshots.Any(n => n.MonitoredDomainId == s.MonitoredDomainId && n.CheckedAt > s.CheckedAt))
            .ExecuteDeleteAsync(cancellationToken);
        deleted += await dbContext.Alerts
            .Where(a => a.State == AlertState.Resolved && a.ResolvedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
        deleted += await dbContext.NotificationMessages
            .Where(m => (m.SentAt != null && m.SentAt < cutoff) || (m.AbandonedAt != null && m.AbandonedAt < cutoff))
            .ExecuteDeleteAsync(cancellationToken);
        return deleted;
    }
}
