using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Monitoring;

public enum NotificationTestResult
{
    Queued,
    InvalidRecipient,
    SmtpNotConfigured,
}

public sealed class NotificationTestService(CertSightDbContext dbContext, ITenantContext tenant, TimeProvider timeProvider)
{
    public async Task<NotificationMessage?> GetLatestAsync(CancellationToken cancellationToken) =>
        await dbContext.NotificationMessages.AsNoTracking().Where(m => m.OrganizationId == null)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).FirstOrDefaultAsync(cancellationToken);

    public async Task<NotificationTestResult> QueueAsync(string recipient, CancellationToken cancellationToken)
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

        dbContext.NotificationMessages.Add(new NotificationMessage(
            accountId, null, recipient, "CertSight : test de notification",
            "Ce message confirme que les notifications SMTP de CertSight fonctionnent.", timeProvider.GetUtcNow()));
        await dbContext.SaveChangesAsync(cancellationToken);
        return NotificationTestResult.Queued;
    }
}
