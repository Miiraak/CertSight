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
    private const int BatchSize = 500;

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
        var deleted = await DeleteBatchesAsync(dbContext.SslCertificateSnapshots
            .Where(s => s.CheckedAt < cutoff
                && dbContext.SslCertificateSnapshots.Any(n => n.MonitoredDomainId == s.MonitoredDomainId && n.CheckedAt > s.CheckedAt)), cancellationToken);
        deleted += await DeleteBatchesAsync(dbContext.DnsRecordSnapshots
            .Where(s => s.CheckedAt < cutoff
                && dbContext.DnsRecordSnapshots.Any(n => n.MonitoredDomainId == s.MonitoredDomainId && n.CheckedAt > s.CheckedAt)), cancellationToken);
        deleted += await DeleteBatchesAsync(dbContext.DomainRegistrationSnapshots
            .Where(s => s.CheckedAt < cutoff
                && dbContext.DomainRegistrationSnapshots.Any(n => n.MonitoredDomainId == s.MonitoredDomainId && n.CheckedAt > s.CheckedAt)), cancellationToken);
        deleted += await DeleteBatchesAsync(dbContext.HttpCheckSnapshots
            .Where(s => s.CheckedAt < cutoff
                && dbContext.HttpCheckSnapshots.Any(n => n.MonitoredDomainId == s.MonitoredDomainId && n.CheckedAt > s.CheckedAt)), cancellationToken);
        deleted += await DeleteBatchesAsync(dbContext.Alerts
            .Where(a => a.State == AlertState.Resolved && a.ResolvedAt < cutoff), cancellationToken);
        deleted += await DeleteBatchesAsync(dbContext.NotificationMessages
            .Where(m => (m.SentAt != null && m.SentAt < cutoff) || (m.AbandonedAt != null && m.AbandonedAt < cutoff)), cancellationToken);
        return deleted;
    }

    private static async Task<int> DeleteBatchesAsync<TEntity>(
        IQueryable<TEntity> rows, CancellationToken cancellationToken) where TEntity : class
    {
        var ids = rows.Select(row => EF.Property<Guid>(row, "Id")).Order().Take(BatchSize);
        var deleted = 0;
        int batch;
        do
        {
            // Recheck eligibility on the deleted row if a concurrent update requeued a notification.
            batch = await rows.Where(row => ids.Contains(EF.Property<Guid>(row, "Id"))).ExecuteDeleteAsync(cancellationToken);
            deleted += batch;
        }
        while (batch == BatchSize);

        return deleted;
    }
}
