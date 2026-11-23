using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CertSight.Worker;

/// <summary>
/// Checks every enabled domain whose last check is older than the configured interval.
/// The only place that bypasses the tenant query filters (docs/security.md §2): each check then runs in the tenant of its domain.
/// </summary>
public sealed partial class MonitoringWorker(
    IServiceScopeFactory scopeFactory, IOptions<MonitoringOptions> options, TimeProvider timeProvider, ILogger<MonitoringWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan _pruneInterval = TimeSpan.FromHours(1);

    private DateTimeOffset _lastPrune = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.PollInterval, timeProvider);
        do
        {
            var checks = 0;
            string? error = null;
            try
            {
                checks = await RunDueChecksAsync(stoppingToken);
                await PruneHistoryAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogCycleFailed(ex);
                error = ex.Message;
            }

            await RecordHeartbeatAsync(checks, error, stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task PruneHistoryAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (now - _lastPrune < _pruneInterval)
        {
            return;
        }

        _lastPrune = now;
        List<Guid> accountIds;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            accountIds = await scope.ServiceProvider.GetRequiredService<CertSightDbContext>()
                .MspAccounts.Select(a => a.Id).ToListAsync(cancellationToken);
        }

        foreach (var accountId in accountIds)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(accountId);
                var deleted = await scope.ServiceProvider.GetRequiredService<RetentionService>().PruneAsync(cancellationToken);
                if (deleted > 0)
                {
                    LogPruned(deleted, accountId);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPruneFailed(ex, accountId);
            }
        }
    }

    private async Task RecordHeartbeatAsync(int checks, string? error, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<WorkerHeartbeatService>().RecordAsync(checks, error, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogHeartbeatFailed(ex);
        }
    }

    private async Task<int> RunDueChecksAsync(CancellationToken cancellationToken)
    {
        var due = await FindDueChecksAsync(cancellationToken);
        if (due.Count == 0)
        {
            return 0;
        }

        LogDue(due.Count);
        await Parallel.ForEachAsync(
            due,
            new ParallelOptions { MaxDegreeOfParallelism = options.Value.MaxParallelChecks, CancellationToken = cancellationToken },
            CheckAsync);
        return due.Count;
    }

    private async Task<List<DueCheck>> FindDueChecksAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var now = timeProvider.GetUtcNow();

        var settings = (await dbContext.MonitoringSettings.IgnoreQueryFilters().ToListAsync(cancellationToken))
            .ToDictionary(s => s.MspAccountId);
        var domains = await dbContext.MonitoredDomains
            .IgnoreQueryFilters()
            .Where(d => d.IsEnabled)
            .Select(d => new
            {
                d.Id,
                d.MspAccountId,
                Requested = d.CheckRequestedAt != null,
                LastSsl = dbContext.SslCertificateSnapshots.IgnoreQueryFilters()
                    .Where(s => s.MonitoredDomainId == d.Id).Max(s => (DateTimeOffset?)s.CheckedAt),
                LastDns = dbContext.DnsRecordSnapshots.IgnoreQueryFilters()
                    .Where(s => s.MonitoredDomainId == d.Id).Max(s => (DateTimeOffset?)s.CheckedAt),
                LastRegistration = dbContext.DomainRegistrationSnapshots.IgnoreQueryFilters()
                    .Where(s => s.MonitoredDomainId == d.Id).Max(s => (DateTimeOffset?)s.CheckedAt),
            })
            .ToListAsync(cancellationToken);

        return domains
            .Select(d => new DueCheck(
                d.Id,
                d.MspAccountId,
                CheckPlanner.Plan(
                    settings.GetValueOrDefault(d.MspAccountId) ?? new MonitoringSettings(d.MspAccountId),
                    new CheckState(d.LastSsl, d.LastDns, d.LastRegistration, d.Requested),
                    now)))
            .Where(c => c.Kinds != CheckKinds.None)
            .ToList();
    }

    // One failing domain must not stop the others.
    private async ValueTask CheckAsync(DueCheck item, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(item.MspAccountId);
            await scope.ServiceProvider.GetRequiredService<DomainCheckRunner>().RunAsync(item.DomainId, item.Kinds, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCheckFailed(ex, item.DomainId);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Monitoring cycle failed.")]
    private partial void LogCycleFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} old history row(s) deleted for MSP account {AccountId}.")]
    private partial void LogPruned(int count, Guid accountId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Pruning the history of MSP account {AccountId} failed.")]
    private partial void LogPruneFailed(Exception ex, Guid accountId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Recording the Worker heartbeat failed.")]
    private partial void LogHeartbeatFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} domain(s) due for a check.")]
    private partial void LogDue(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Check of domain {DomainId} failed.")]
    private partial void LogCheckFailed(Exception ex, Guid domainId);
}

internal sealed record DueCheck(Guid DomainId, Guid MspAccountId, CheckKinds Kinds);
