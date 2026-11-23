using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

public sealed record WorkerStatus(bool Running, DateTimeOffset? LastCycleAt, string? LastError);

/// <summary>Written by the Worker after each cycle, read by the Web application. Not tenant data: it only says whether the Worker is alive.
/// Uses its own scope because the banner runs concurrently with the page's own queries, and a DbContext is not thread-safe.</summary>
public sealed class WorkerHeartbeatService(IServiceScopeFactory scopeFactory, IOptions<MonitoringOptions> options, TimeProvider timeProvider)
{
    public async Task RecordAsync(int checks, string? error, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var heartbeat = await dbContext.WorkerHeartbeats.SingleOrDefaultAsync(h => h.Name == WorkerHeartbeat.MonitoringName, cancellationToken);
        if (heartbeat is null)
        {
            heartbeat = new WorkerHeartbeat(WorkerHeartbeat.MonitoringName);
            dbContext.WorkerHeartbeats.Add(heartbeat);
        }

        heartbeat.Record(timeProvider.GetUtcNow(), checks, error);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<WorkerStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var heartbeat = await dbContext.WorkerHeartbeats.AsNoTracking()
            .SingleOrDefaultAsync(h => h.Name == WorkerHeartbeat.MonitoringName, cancellationToken);
        return heartbeat is null
            ? new WorkerStatus(false, null, null)
            : new WorkerStatus(heartbeat.IsAlive(timeProvider.GetUtcNow(), options.Value.PollInterval), heartbeat.LastCycleAt, heartbeat.LastError);
    }
}
