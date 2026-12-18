using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CertSight.Worker;

public sealed partial class DueCheckScheduler(
    IServiceScopeFactory scopeFactory,
    IOptions<MonitoringOptions> options,
    TimeProvider timeProvider,
    ILogger<DueCheckScheduler> logger)
{
    private static readonly TimeSpan _leaseMargin = TimeSpan.FromMinutes(5);

    public async Task<int> RunDueChecksAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var parallelism = Math.Max(1, options.Value.MaxParallelChecks);
        var completed = 0;
        Guid? cursor = null;
        while (true)
        {
            List<DomainCandidate> candidates;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
                var due = from monitor in db.DomainMonitors.IgnoreQueryFilters()
                          join domain in db.MonitoredDomains.IgnoreQueryFilters()
                              on monitor.MonitoredDomainId equals domain.Id
                          where domain.IsEnabled && monitor.IsEnabled
                                    && (monitor.LeaseExpiresAt == null || monitor.LeaseExpiresAt <= now)
                                    && (domain.CheckRequestedAt != null || monitor.NextRunAt <= now)
                          select new { domain.Id, domain.MspAccountId };
                if (cursor is { } lastId)
                {
                    due = due.Where(domain => domain.Id.CompareTo(lastId) > 0);
                }

                candidates = await due.Distinct().OrderBy(domain => domain.Id).Take(parallelism)
                    .Select(domain => new DomainCandidate(domain.Id, domain.MspAccountId))
                    .ToListAsync(cancellationToken);
            }

            if (candidates.Count == 0)
            {
                return completed;
            }

            // Advance even on failed or locked checks; they can be retried on the next cycle without starving later domains.
            cursor = candidates[^1].DomainId;
            await Parallel.ForEachAsync(
                candidates,
                new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellationToken },
                async (candidate, token) =>
                {
                    if (await CheckAsync(candidate, token))
                    {
                        Interlocked.Increment(ref completed);
                    }
                });
        }
    }

    private async ValueTask<bool> CheckAsync(DomainCandidate candidate, CancellationToken stoppingToken)
    {
        try
        {
            await using var lockScope = scopeFactory.CreateAsyncScope();
            var lockDb = lockScope.ServiceProvider.GetRequiredService<CertSightDbContext>();
            var connectionString = new NpgsqlConnectionStringBuilder(lockDb.Database.GetConnectionString()) { Pooling = false }.ConnectionString;
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(stoppingToken);
            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(hashtextextended(@key, 0))", connection);
            command.Parameters.AddWithValue("key", candidate.DomainId.ToString());
            if (await command.ExecuteScalarAsync(stoppingToken) is not true)
            {
                return false;
            }

            var lease = await TryLeaseAsync(candidate, stoppingToken);
            if (lease is null)
            {
                return false;
            }

            var succeeded = false;
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                deadline.CancelAfter(options.Value.CheckTimeout * 4);
                await using var scope = scopeFactory.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(candidate.AccountId);
                succeeded = await scope.ServiceProvider.GetRequiredService<DomainCheckRunner>()
                    .RunAsync(candidate.DomainId, lease.Kinds, deadline.Token, updateSchedule: false);
                return succeeded;
            }
            finally
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try
                {
                    await ReleaseAsync(candidate, lease.Id, succeeded, cleanup.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || cleanup.IsCancellationRequested)
                {
                    LogReleaseFailed(ex, candidate.DomainId);
                }
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            LogCheckFailed(ex, candidate.DomainId);
            return false;
        }
    }

    private async Task<Lease?> TryLeaseAsync(DomainCandidate candidate, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(candidate.AccountId);
        var db = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var monitors = await db.DomainMonitors
            .FromSqlInterpolated($"""
                SELECT * FROM "DomainMonitors"
                WHERE "MspAccountId" = {candidate.AccountId} AND "MonitoredDomainId" = {candidate.DomainId}
                ORDER BY "Id" FOR UPDATE SKIP LOCKED
                """)
            .IgnoreQueryFilters()
            .ToListAsync(cancellationToken);
        if (monitors.Count == 0)
        {
            return null;
        }

        var domain = await db.MonitoredDomains.SingleOrDefaultAsync(d => d.Id == candidate.DomainId && d.IsEnabled, cancellationToken);
        if (domain is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        if (monitors.Any(m => m.LeaseExpiresAt > now))
        {
            return null;
        }

        var due = monitors.Where(m => m.IsEnabled && (domain.CheckRequestedAt is not null || m.NextRunAt <= now)).ToList();
        if (due.Count == 0)
        {
            return null;
        }

        var id = Guid.NewGuid();
        var expiresAt = now + (options.Value.CheckTimeout * 4) + _leaseMargin;
        var kinds = CheckKinds.None;
        foreach (var monitor in due)
        {
            monitor.SetLease(id, expiresAt);
            kinds |= monitor.Kind;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Lease(id, kinds);
    }

    private async Task ReleaseAsync(DomainCandidate candidate, Guid leaseId, bool succeeded, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(candidate.AccountId);
        var db = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var monitors = db.DomainMonitors.Where(m => m.MonitoredDomainId == candidate.DomainId && m.LeaseId == leaseId);
        if (succeeded)
        {
            var now = timeProvider.GetUtcNow();
            await monitors.ExecuteUpdateAsync(update => update
                .SetProperty(m => m.NextRunAt, m => now.AddMinutes(m.IntervalMinutes))
                .SetProperty(m => m.LeaseId, (Guid?)null)
                .SetProperty(m => m.LeaseExpiresAt, (DateTimeOffset?)null), cancellationToken);
        }
        else
        {
            await monitors.ExecuteUpdateAsync(update => update
                .SetProperty(m => m.LeaseId, (Guid?)null)
                .SetProperty(m => m.LeaseExpiresAt, (DateTimeOffset?)null), cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Check of domain {DomainId} failed.")]
    private partial void LogCheckFailed(Exception ex, Guid domainId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Releasing the lease of domain {DomainId} failed; it will expire.")]
    private partial void LogReleaseFailed(Exception ex, Guid domainId);

    private sealed record DomainCandidate(Guid DomainId, Guid AccountId);

    private sealed record Lease(Guid Id, CheckKinds Kinds);
}
