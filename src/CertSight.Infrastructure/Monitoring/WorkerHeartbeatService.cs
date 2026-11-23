using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CertSight.Infrastructure.Monitoring;

public sealed record WorkerStatus(
    bool Running,
    bool Busy,
    bool Paused,
    bool RestartPending,
    DateTimeOffset? StartedAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? LastCycleAt,
    int LastCycleChecks,
    TimeSpan LastCycleDuration,
    string? LastError,
    string? Host,
    string? Version,
    TimeSpan PollInterval,
    DateTimeOffset? LastPruneAt,
    int LastPruneDeleted)
{
    public bool NeverStarted => LastSeenAt is null;

    internal static WorkerStatus None(bool paused = false) =>
        new(false, false, paused, false, null, null, null, 0, TimeSpan.Zero, null, null, null, TimeSpan.Zero, null, 0);
}

/// <summary>Orders for the Worker, as last given by an administrator.</summary>
public sealed record WorkerOrders(
    DateTimeOffset? PausedAt, DateTimeOffset? RestartRequestedAt, DateTimeOffset? CycleRequestedAt, DateTimeOffset? PruneRequestedAt)
{
    public bool Paused => PausedAt is not null;

    internal static WorkerOrders From(WorkerControl? control) =>
        control is null ? new(null, null, null, null) : new(control.PausedAt, control.RestartRequestedAt, control.CycleRequestedAt, control.PruneRequestedAt);
}

/// <summary>
/// Written by the Worker (start, beats, end of cycles), read by the Web application. Not tenant data: it only says whether the
/// Worker is alive. Every call uses its own scope because the banner runs concurrently with the page's own queries,
/// and a DbContext is not thread-safe.
/// </summary>
public sealed class WorkerHeartbeatService(IServiceScopeFactory scopeFactory, TimeProvider timeProvider)
{
    public async Task StartAsync(string host, string version, TimeSpan beatInterval, TimeSpan pollInterval, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var heartbeat = await GetOrAddAsync(dbContext, cancellationToken);
        heartbeat.Start(timeProvider.GetUtcNow(), host, version, beatInterval, pollInterval);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Records a sign of life and returns the current orders of the administrators.</summary>
    public async Task<WorkerOrders> BeatAsync(bool busy, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var heartbeat = await GetOrAddAsync(dbContext, cancellationToken);
        heartbeat.Beat(timeProvider.GetUtcNow(), busy);
        await dbContext.SaveChangesAsync(cancellationToken);
        return WorkerOrders.From(await dbContext.WorkerControls.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Name == WorkerHeartbeat.MonitoringName, cancellationToken));
    }

    public async Task<WorkerOrders> GetOrdersAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        return WorkerOrders.From(await dbContext.WorkerControls.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Name == WorkerHeartbeat.MonitoringName, cancellationToken));
    }

    public async Task RecordCycleAsync(int checks, TimeSpan duration, string? error, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var heartbeat = await GetOrAddAsync(dbContext, cancellationToken);
        var now = timeProvider.GetUtcNow();
        heartbeat.RecordCycle(now, checks, duration, error);
        heartbeat.Beat(now, busy: false);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task RecordPruneAsync(int deleted, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var heartbeat = await GetOrAddAsync(dbContext, cancellationToken);
        heartbeat.RecordPrune(timeProvider.GetUtcNow(), deleted);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<WorkerStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var heartbeat = await dbContext.WorkerHeartbeats.AsNoTracking()
            .SingleOrDefaultAsync(h => h.Name == WorkerHeartbeat.MonitoringName, cancellationToken);
        var control = await dbContext.WorkerControls.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Name == WorkerHeartbeat.MonitoringName, cancellationToken);
        var paused = control?.IsPaused == true;

        return heartbeat is null
            ? WorkerStatus.None(paused)
            : new WorkerStatus(
                heartbeat.IsAlive(timeProvider.GetUtcNow()),
                heartbeat.IsBusy,
                paused,
                control?.RestartRequestedAt is { } restart && restart > heartbeat.StartedAt,
                heartbeat.StartedAt,
                heartbeat.LastSeenAt,
                heartbeat.LastCycleAt,
                heartbeat.LastCycleChecks,
                TimeSpan.FromMilliseconds(heartbeat.LastCycleDurationMs),
                heartbeat.LastError,
                heartbeat.Host,
                heartbeat.Version,
                TimeSpan.FromSeconds(heartbeat.PollIntervalSeconds),
                heartbeat.LastPruneAt,
                heartbeat.LastPruneDeleted);
    }

    private static async Task<WorkerHeartbeat> GetOrAddAsync(CertSightDbContext dbContext, CancellationToken cancellationToken)
    {
        var heartbeat = await dbContext.WorkerHeartbeats.SingleOrDefaultAsync(h => h.Name == WorkerHeartbeat.MonitoringName, cancellationToken);
        if (heartbeat is null)
        {
            heartbeat = new WorkerHeartbeat(WorkerHeartbeat.MonitoringName);
            dbContext.WorkerHeartbeats.Add(heartbeat);
        }

        return heartbeat;
    }
}
