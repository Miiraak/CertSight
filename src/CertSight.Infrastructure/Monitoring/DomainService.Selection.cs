using CertSight.Core.Monitoring;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Monitoring;

public enum DomainSelectionAction
{
    Enable,
    Disable,
    Check,
    Delete,
}

public sealed record DomainSelectionResult(int Affected, bool NotFound = false, bool ChecksDisabled = false);

public sealed partial class DomainService
{
    public const int MaxSelectionSize = 25;

    public async Task<DomainSelectionResult> ApplySelectionAsync(
        IReadOnlyCollection<Guid> ids, DomainSelectionAction action, CancellationToken cancellationToken)
    {
        if (ids.Count is 0 or > MaxSelectionSize)
        {
            throw new ArgumentOutOfRangeException(nameof(ids));
        }

        var accountId = tenant.MspAccountId ?? throw new InvalidOperationException("A domain selection requires a tenant.");
        var selectedIds = ids.Distinct().ToArray();
        var domains = await dbContext.MonitoredDomains.Where(domain => selectedIds.Contains(domain.Id)).ToListAsync(cancellationToken);
        if (domains.Count != selectedIds.Length)
        {
            return new(0, NotFound: true);
        }

        if (action == DomainSelectionAction.Check)
        {
            var settings = await GetSettingsAsync(accountId, cancellationToken);
            if (settings.EnabledKinds == CheckKinds.None)
            {
                return new(0, ChecksDisabled: true);
            }

            domains.RemoveAll(domain => !domain.IsEnabled);
        }

        var now = timeProvider.GetUtcNow();
        foreach (var domain in domains)
        {
            switch (action)
            {
                case DomainSelectionAction.Enable:
                    domain.Enable();
                    break;
                case DomainSelectionAction.Disable:
                    domain.Disable();
                    break;
                case DomainSelectionAction.Check:
                    domain.RequestCheck(now);
                    break;
                case DomainSelectionAction.Delete:
                    dbContext.MonitoredDomains.Remove(domain);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(action));
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        foreach (var domain in domains)
        {
            LogChanged(logger, domain.Id, action switch
            {
                DomainSelectionAction.Enable => "enabled",
                DomainSelectionAction.Disable => "disabled",
                DomainSelectionAction.Check => "queued for a check",
                _ => "deleted",
            }, tenant.UserId, accountId);
        }

        return new(domains.Count);
    }
}
