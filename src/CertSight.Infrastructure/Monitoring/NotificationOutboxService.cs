using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Monitoring;

public enum NotificationTestResult
{
    Queued,
    InvalidRecipient,
    SmtpNotConfigured,
    TooFrequent,
}

public sealed record NotificationListItem(
    Guid Id,
    string? OrganizationName,
    string Recipient,
    string Subject,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    DateTimeOffset NextAttemptAt,
    int AttemptCount,
    NotificationFailure? LastFailure,
    NotificationStatus Status);

/// <summary>Outbox of the current tenant as seen by its administrator: history, test messages and manual retry.</summary>
public sealed partial class NotificationOutboxService(
    CertSightDbContext dbContext, ITenantContext tenant, TimeProvider timeProvider, ILogger<NotificationOutboxService> logger)
{
    public const int HistorySize = 20;

    /// <summary>Minimum delay between two test messages of an account, so the form cannot be used to flood a mailbox.</summary>
    public static readonly TimeSpan TestInterval = TimeSpan.FromMinutes(1);

    public async Task<NotificationMessage?> GetLatestTestAsync(CancellationToken cancellationToken) =>
        await dbContext.NotificationMessages.AsNoTracking().Where(m => m.OrganizationId == null)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).FirstOrDefaultAsync(cancellationToken);

    public async Task<List<NotificationListItem>> ListRecentAsync(CancellationToken cancellationToken)
    {
        var messages = await (from m in dbContext.NotificationMessages.AsNoTracking()
                              join o in dbContext.Organizations on m.OrganizationId equals (Guid?)o.Id into organizations
                              from o in organizations.DefaultIfEmpty()
                              orderby m.CreatedAt descending, m.Id descending
                              select new { Message = m, OrganizationName = o == null ? null : o.Name })
            .Take(HistorySize)
            .ToListAsync(cancellationToken);
        return messages.ConvertAll(x => new NotificationListItem(
            x.Message.Id, x.OrganizationName, x.Message.Recipient, x.Message.Subject, x.Message.CreatedAt, x.Message.SentAt,
            x.Message.NextAttemptAt, x.Message.AttemptCount, x.Message.LastFailure, x.Message.Status));
    }

    public Task<int> CountFailedAsync(CancellationToken cancellationToken) =>
        dbContext.NotificationMessages.CountAsync(m => m.SentAt == null && m.LastAttemptFailed, cancellationToken);

    public async Task<NotificationTestResult> QueueTestAsync(string recipient, CancellationToken cancellationToken)
    {
        var accountId = tenant.MspAccountId ?? throw new InvalidOperationException("A test notification requires a tenant.");
        recipient = recipient.Trim();
        if (!EmailAddressValidator.IsValid(recipient))
        {
            return NotificationTestResult.InvalidRecipient;
        }

        if (!await dbContext.SmtpSettings.AnyAsync(cancellationToken))
        {
            return NotificationTestResult.SmtpNotConfigured;
        }

        var now = timeProvider.GetUtcNow();
        var since = now - TestInterval;
        if (await dbContext.NotificationMessages.AnyAsync(m => m.OrganizationId == null && m.CreatedAt > since, cancellationToken))
        {
            return NotificationTestResult.TooFrequent;
        }

        var message = new NotificationMessage(
            accountId, null, recipient, "CertSight : test de notification",
            """
            Ce message confirme que les notifications SMTP de CertSight fonctionnent.

            --
            Message automatique envoyé par CertSight depuis la page Serveur SMTP.
            """, now);
        dbContext.NotificationMessages.Add(message);
        await dbContext.SaveChangesAsync(cancellationToken);
        LogTestQueued(logger, message.Id, accountId, tenant.UserId);
        return NotificationTestResult.Queued;
    }

    /// <summary>
    /// Schedules every failed or abandoned message for an immediate new series of attempts.
    /// Messages being sent right now are left to their current attempt.
    /// </summary>
    public async Task<int> RetryFailedAsync(CancellationToken cancellationToken)
    {
        var accountId = tenant.MspAccountId ?? throw new InvalidOperationException("Retrying notifications requires a tenant.");
        var now = timeProvider.GetUtcNow();
        var count = await dbContext.NotificationMessages
            .Where(m => m.SentAt == null && m.LastAttemptFailed && (m.LeaseExpiresAt == null || m.LeaseExpiresAt <= now))
            .ExecuteUpdateAsync(u => u
                .SetProperty(m => m.AbandonedAt, (DateTimeOffset?)null)
                .SetProperty(m => m.AttemptCount, 0)
                .SetProperty(m => m.NextAttemptAt, now)
                .SetProperty(m => m.LastAttemptFailed, false)
                .SetProperty(m => m.LastFailure, (NotificationFailure?)null)
                .SetProperty(m => m.LeaseId, (Guid?)null)
                .SetProperty(m => m.LeaseExpiresAt, (DateTimeOffset?)null), cancellationToken);
        LogRetried(logger, count, accountId, tenant.UserId);
        return count;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Test notification {NotificationId} queued for MSP account {MspAccountId} by {ActorId}.")]
    private static partial void LogTestQueued(ILogger logger, Guid notificationId, Guid mspAccountId, Guid? actorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} failed notifications rescheduled for MSP account {MspAccountId} by {ActorId}.")]
    private static partial void LogRetried(ILogger logger, int count, Guid mspAccountId, Guid? actorId);
}
