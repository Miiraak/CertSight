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
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.PollInterval, timeProvider);
        do
        {
            try
            {
                await RunDueChecksAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogCycleFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunDueChecksAsync(CancellationToken cancellationToken)
    {
        var due = await FindDueDomainsAsync(cancellationToken);
        if (due.Count == 0)
        {
            return;
        }

        LogDue(due.Count);
        await Parallel.ForEachAsync(
            due,
            new ParallelOptions { MaxDegreeOfParallelism = options.Value.MaxParallelChecks, CancellationToken = cancellationToken },
            CheckAsync);
    }

    private async Task<List<(Guid DomainId, Guid MspAccountId)>> FindDueDomainsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var threshold = timeProvider.GetUtcNow() - options.Value.CheckInterval;

        var due = await dbContext.MonitoredDomains
            .IgnoreQueryFilters()
            .Where(d => d.IsEnabled
                && !dbContext.SslCertificateSnapshots.IgnoreQueryFilters()
                    .Any(s => s.MonitoredDomainId == d.Id && s.CheckedAt > threshold))
            .Select(d => new { d.Id, d.MspAccountId })
            .ToListAsync(cancellationToken);

        return due.Select(d => (d.Id, d.MspAccountId)).ToList();
    }

    // One failing domain must not stop the others.
    private async ValueTask CheckAsync((Guid DomainId, Guid MspAccountId) item, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(item.MspAccountId);
            await scope.ServiceProvider.GetRequiredService<DomainCheckRunner>().RunAsync(item.DomainId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCheckFailed(ex, item.DomainId);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Monitoring cycle failed.")]
    private partial void LogCycleFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} domain(s) due for a check.")]
    private partial void LogDue(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Check of domain {DomainId} failed.")]
    private partial void LogCheckFailed(Exception ex, Guid domainId);
}
