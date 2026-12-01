using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Orders to the monitoring Worker, given from the server console. The Worker is shared by every MSP account:
/// callers must be restricted to server administrators (<c>AuthorizationPolicies.RequireServerAdmin</c>).
/// </summary>
public sealed partial class WorkerControlService(CertSightDbContext dbContext, TimeProvider timeProvider, ILogger<WorkerControlService> logger)
{
    public async Task<WorkerOrders> GetAsync(CancellationToken cancellationToken) =>
        WorkerOrders.From(await dbContext.WorkerControls.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Name == WorkerHeartbeat.MonitoringName, cancellationToken));

    public Task PauseAsync(Guid? actorId, CancellationToken cancellationToken) =>
        ChangeAsync("paused", actorId, c => c.Pause(timeProvider.GetUtcNow()), cancellationToken);

    public Task ResumeAsync(Guid? actorId, CancellationToken cancellationToken) =>
        ChangeAsync("resumed", actorId, c => c.Resume(), cancellationToken);

    /// <summary>The Worker stops; its service manager (systemd, Windows service) starts it again.</summary>
    public Task RequestRestartAsync(Guid? actorId, CancellationToken cancellationToken) =>
        ChangeAsync("restart requested", actorId, c => c.RequestRestart(timeProvider.GetUtcNow()), cancellationToken);

    public Task RequestCycleAsync(Guid? actorId, CancellationToken cancellationToken) =>
        ChangeAsync("check cycle requested", actorId, c => c.RequestCycle(timeProvider.GetUtcNow()), cancellationToken);

    public Task RequestPruneAsync(Guid? actorId, CancellationToken cancellationToken) =>
        ChangeAsync("history purge requested", actorId, c => c.RequestPrune(timeProvider.GetUtcNow()), cancellationToken);

    private async Task ChangeAsync(string change, Guid? actorId, Action<WorkerControl> apply, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('CertSight.WorkerControl', 0))", cancellationToken);
        var control = await dbContext.WorkerControls.SingleOrDefaultAsync(c => c.Name == WorkerHeartbeat.MonitoringName, cancellationToken);
        if (control is null)
        {
            control = new WorkerControl(WorkerHeartbeat.MonitoringName);
            dbContext.WorkerControls.Add(control);
        }

        apply(control);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogChanged(logger, change, actorId);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Worker order: {Change} by {ActorId}.")]
    private static partial void LogChanged(ILogger logger, string change, Guid? actorId);
}
