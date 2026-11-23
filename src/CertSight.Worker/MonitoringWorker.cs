using System.Diagnostics;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;

namespace CertSight.Worker;

/// <summary>
/// Checks every enabled domain whose last check is older than the configured interval.
/// The only place that bypasses the tenant query filters (docs/security.md §2): each check then runs in the tenant of its domain.
/// Two loops run side by side: the beat loop reports that the Worker is alive and applies the orders of the server console
/// (pause, restart, run now, purge), so a long check cycle never makes the Worker look stopped; the cycle loop runs the checks.
/// </summary>
public sealed partial class MonitoringWorker(
    IServiceScopeFactory scopeFactory,
    WorkerHeartbeatService heartbeat,
    IHostApplicationLifetime lifetime,
    IHostLifetime hostLifetime,
    IOptions<MonitoringOptions> options,
    TimeProvider timeProvider,
    ILogger<MonitoringWorker> logger)
    : BackgroundService
{
    private const int RestartExitCode = 1;

    private static readonly TimeSpan _pruneInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan _startRetryDelay = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _wake = new(0, 1);

    private DateTimeOffset _lastPrune = DateTimeOffset.MinValue;
    private volatile bool _busy;
    private volatile bool _paused;
    private volatile bool _runNowRequested;
    private volatile bool _pruneRequested;
    private DateTimeOffset? _handledRestart;
    private DateTimeOffset? _handledCycle;
    private DateTimeOffset? _handledPrune;

    public override void Dispose()
    {
        _wake.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RegisterStartAsync(stoppingToken);
        await Task.WhenAll(BeatLoopAsync(stoppingToken), CycleLoopAsync(stoppingToken));
    }

    // The Worker starts even when the database is not ready yet: it keeps trying instead of exiting.
    private async Task RegisterStartAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                await heartbeat.StartAsync(
                    Environment.MachineName, ServerStatusService.ApplicationVersion, options.Value.HeartbeatInterval, options.Value.PollInterval, cancellationToken);

                // Orders given before this start are not replayed (a restart order would otherwise restart the Worker forever).
                var orders = await heartbeat.GetOrdersAsync(cancellationToken);
                _paused = orders.Paused;
                _handledRestart = orders.RestartRequestedAt;
                _handledCycle = orders.CycleRequestedAt;
                _handledPrune = orders.PruneRequestedAt;
                return;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogStartFailed(ex);
                await Task.Delay(_startRetryDelay, cancellationToken);
            }
        }
    }

    private async Task BeatLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.HeartbeatInterval, timeProvider);
        do
        {
            try
            {
                Apply(await heartbeat.BeatAsync(_busy, stoppingToken));
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogHeartbeatFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private void Apply(WorkerOrders orders)
    {
        _paused = orders.Paused;
        if (orders.RestartRequestedAt != _handledRestart)
        {
            _handledRestart = orders.RestartRequestedAt;
            LogRestartRequested();
            if (OperatingSystem.IsWindows() && hostLifetime is WindowsServiceLifetime service)
            {
                // A non-zero exit code makes the service manager apply its recovery actions (deploy/windows/install-services.ps1).
                service.ExitCode = RestartExitCode;
            }

            lifetime.StopApplication();
            return;
        }

        if (orders.PruneRequestedAt != _handledPrune)
        {
            _handledPrune = orders.PruneRequestedAt;
            _pruneRequested = true;
            Wake();
        }

        if (orders.CycleRequestedAt != _handledCycle)
        {
            _handledCycle = orders.CycleRequestedAt;
            _runNowRequested = true;
            Wake();
        }
    }

    private void Wake()
    {
        if (_wake.CurrentCount == 0)
        {
            try
            {
                _wake.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signaled.
            }
        }
    }

    private async Task CycleLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var runNow = _runNowRequested;
            var prune = _pruneRequested;
            _runNowRequested = false;
            _pruneRequested = false;

            if (!_paused || runNow || prune)
            {
                await CycleAsync(runNow || !_paused, prune, stoppingToken);
            }

            await _wake.WaitAsync(options.Value.PollInterval, stoppingToken);
        }
    }

    private async Task CycleAsync(bool checkDomains, bool forcePrune, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var checks = 0;
        string? error = null;
        _busy = true;
        try
        {
            if (checkDomains)
            {
                checks = await RunDueChecksAsync(cancellationToken);
            }

            await PruneHistoryAsync(forcePrune, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogCycleFailed(ex);
            error = ex.Message;
        }
        finally
        {
            _busy = false;
        }

        try
        {
            await heartbeat.RecordCycleAsync(checks, watch.Elapsed, error, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogHeartbeatFailed(ex);
        }
    }

    private async Task PruneHistoryAsync(bool force, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (!force && now - _lastPrune < _pruneInterval)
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

        var total = 0;
        foreach (var accountId in accountIds)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(accountId);
                var deleted = await scope.ServiceProvider.GetRequiredService<RetentionService>().PruneAsync(cancellationToken);
                total += deleted;
                if (deleted > 0)
                {
                    LogPruned(deleted, accountId);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogPruneFailed(ex, accountId);
            }
        }

        await heartbeat.RecordPruneAsync(total, cancellationToken);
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

    // One failing domain must not stop the others, and a stuck one must not hold the cycle: each check has a deadline.
    private async ValueTask CheckAsync(DueCheck item, CancellationToken stoppingToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(options.Value.CheckTimeout * 4);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(item.MspAccountId);
            await scope.ServiceProvider.GetRequiredService<DomainCheckRunner>().RunAsync(item.DomainId, item.Kinds, deadline.Token);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            LogCheckFailed(ex, item.DomainId);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Registering the Worker start failed; retrying.")]
    private partial void LogStartFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Restart requested from the server console: stopping the Worker.")]
    private partial void LogRestartRequested();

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
