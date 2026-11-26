using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CertSight.Worker;

public sealed partial class NotificationScheduler(
    IServiceScopeFactory scopeFactory,
    IOptions<MonitoringOptions> options,
    TimeProvider timeProvider,
    ILogger<NotificationScheduler> logger)
{
    private const int BatchSize = 100;

    public async Task ProcessAsync(CancellationToken cancellationToken)
    {
        List<Candidate> candidates;
        var now = timeProvider.GetUtcNow();
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
            var disabledAccounts = db.MonitoringSettings.IgnoreQueryFilters()
                .Where(s => s.NotificationsEnabledOverride == false)
                .Select(s => s.MspAccountId);
            candidates = await db.NotificationMessages.IgnoreQueryFilters()
                .Where(m => m.SentAt == null && m.NextAttemptAt <= now && (m.LeaseExpiresAt == null || m.LeaseExpiresAt <= now)
                    && (m.OrganizationId == null || !disabledAccounts.Contains(m.MspAccountId)))
                .OrderBy(m => m.NextAttemptAt).ThenBy(m => m.Id).Take(BatchSize)
                .Select(m => new Candidate(m.Id, m.MspAccountId)).ToListAsync(cancellationToken);
        }

        await Parallel.ForEachAsync(
            candidates,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.Value.MaxParallelChecks), CancellationToken = cancellationToken },
            SendAsync);
    }

    private async ValueTask SendAsync(Candidate candidate, CancellationToken stoppingToken)
    {
        try
        {
            await using var lockScope = scopeFactory.CreateAsyncScope();
            var lockDb = lockScope.ServiceProvider.GetRequiredService<CertSightDbContext>();
            var connectionString = new NpgsqlConnectionStringBuilder(lockDb.Database.GetConnectionString()) { Pooling = false }.ConnectionString;
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(stoppingToken);
            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(hashtextextended(@key, 0))", connection);
            command.Parameters.AddWithValue("key", $"smtp:{candidate.Id}");
            if (await command.ExecuteScalarAsync(stoppingToken) is not true)
            {
                return;
            }

            var leaseId = await TryLeaseAsync(candidate, stoppingToken);
            if (leaseId is null)
            {
                return;
            }

            var sent = false;
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                deadline.CancelAfter(options.Value.CheckTimeout);
                await using var scope = scopeFactory.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(candidate.AccountId);
                var db = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
                var notification = await db.NotificationMessages.SingleAsync(m => m.Id == candidate.Id && m.LeaseId == leaseId, deadline.Token);
                var settings = await db.SmtpSettings.SingleAsync(deadline.Token);
                await scope.ServiceProvider.GetRequiredService<SmtpTransport>().SendAsync(settings, notification, deadline.Token);
                sent = true;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogSendFailed(candidate.Id, ex.GetType().Name);
            }
            finally
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try
                {
                    await CompleteAsync(candidate, leaseId.Value, sent, cleanup.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || cleanup.IsCancellationRequested)
                {
                    LogCompletionFailed(candidate.Id, ex.GetType().Name);
                }
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            LogSendFailed(candidate.Id, ex.GetType().Name);
        }
    }

    private async Task<Guid?> TryLeaseAsync(Candidate candidate, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(candidate.AccountId);
        var db = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var notification = (await db.NotificationMessages.FromSqlInterpolated($"""
            SELECT * FROM "NotificationMessages"
            WHERE "Id" = {candidate.Id} AND "MspAccountId" = {candidate.AccountId}
            FOR UPDATE SKIP LOCKED
            """).IgnoreQueryFilters().ToListAsync(cancellationToken)).SingleOrDefault();
        var now = timeProvider.GetUtcNow();
        if (notification is null || notification.SentAt is not null || notification.NextAttemptAt > now || notification.LeaseExpiresAt > now)
        {
            return null;
        }

        if (notification.OrganizationId is not null
            && await db.MonitoringSettings.AnyAsync(s => s.NotificationsEnabledOverride == false, cancellationToken))
        {
            return null;
        }

        var leaseId = Guid.NewGuid();
        notification.SetLease(leaseId, now + options.Value.CheckTimeout + TimeSpan.FromMinutes(5));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return leaseId;
    }

    private async Task CompleteAsync(Candidate candidate, Guid leaseId, bool sent, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(candidate.AccountId);
        var db = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var notification = await db.NotificationMessages.SingleOrDefaultAsync(m => m.Id == candidate.Id && m.LeaseId == leaseId, cancellationToken);
        if (notification is null)
        {
            throw new InvalidOperationException("Notification lease no longer belongs to this Worker.");
        }

        if (sent)
        {
            notification.MarkSent(timeProvider.GetUtcNow());
        }
        else
        {
            notification.MarkFailed(timeProvider.GetUtcNow());
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification {NotificationId} failed ({ErrorType}); it will be retried.")]
    private partial void LogSendFailed(Guid notificationId, string errorType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Notification {NotificationId} could not be finalized ({ErrorType}); its lease will expire.")]
    private partial void LogCompletionFailed(Guid notificationId, string errorType);

    private sealed record Candidate(Guid Id, Guid AccountId);
}
