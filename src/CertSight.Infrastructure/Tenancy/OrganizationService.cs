using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CertSight.Infrastructure.Tenancy;

public enum OrganizationDeletionResult
{
    Deleted,
    NotFound,
    HasDomains,
}

public enum NotificationRecipientsResult
{
    Saved,
    NotFound,
    Invalid,
}

/// <summary>
/// Organizations of the current tenant. Reads and changes go through the tenant query filters:
/// an organization of another MSP account is reported as not found.
/// </summary>
public sealed partial class OrganizationService(CertSightDbContext dbContext, ITenantContext tenant, ILogger<OrganizationService> logger)
{
    public Task<List<Organization>> ListAsync(CancellationToken cancellationToken) =>
        dbContext.Organizations.AsNoTracking().OrderBy(o => o.Name).ThenBy(o => o.Id).ToListAsync(cancellationToken);

    public Task<Organization?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Organizations.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id, cancellationToken);

    public Task<Organization> CreateAsync(string name, CancellationToken cancellationToken) =>
        CreateAsync(name, new OrganizationProfile(), cancellationToken);

    public async Task<Organization> CreateAsync(string name, OrganizationProfile profile, CancellationToken cancellationToken)
    {
        var mspAccountId = tenant.MspAccountId
            ?? throw new InvalidOperationException("An organization can only be created for a tenant.");

        var organization = new Organization(mspAccountId, name);
        organization.SetProfile(profile);
        dbContext.Organizations.Add(organization);
        await dbContext.SaveChangesAsync(cancellationToken);
        LogChanged(logger, organization.Id, "created", tenant.UserId, mspAccountId);
        return organization;
    }

    /// <returns><see langword="false"/> if the organization is not visible to the current tenant.</returns>
    public Task<bool> RenameAsync(Guid id, string name, CancellationToken cancellationToken) =>
        UpdateAsync(id, name, null, cancellationToken);

    public async Task<bool> UpdateAsync(Guid id, string name, OrganizationProfile? profile, CancellationToken cancellationToken)
    {
        var organization = await dbContext.Organizations.SingleOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (organization is null)
        {
            return false;
        }

        organization.Rename(name);
        if (profile is not null)
        {
            organization.SetProfile(profile);
        }
        await dbContext.SaveChangesAsync(cancellationToken);
        LogChanged(logger, organization.Id, "updated", tenant.UserId, organization.MspAccountId);
        return true;
    }

    public async Task<NotificationRecipientsResult> SaveNotificationRecipientsAsync(Guid id, IEnumerable<string> recipients, CancellationToken cancellationToken)
    {
        var organization = await dbContext.Organizations.SingleOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (organization is null)
        {
            return NotificationRecipientsResult.NotFound;
        }

        if (!organization.TrySetNotificationRecipients(recipients))
        {
            return NotificationRecipientsResult.Invalid;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        LogChanged(logger, organization.Id, "notification recipients updated", tenant.UserId, organization.MspAccountId);
        return NotificationRecipientsResult.Saved;
    }

    /// <summary>Deletes the organization and its memberships; refused while it still has domains.</summary>
    public async Task<OrganizationDeletionResult> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var organization = await dbContext.Organizations.SingleOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (organization is null)
        {
            return OrganizationDeletionResult.NotFound;
        }

        if (await dbContext.MonitoredDomains.AnyAsync(d => d.OrganizationId == id, cancellationToken))
        {
            return OrganizationDeletionResult.HasDomains;
        }

        dbContext.Organizations.Remove(organization);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            LogChanged(logger, organization.Id, "deleted", tenant.UserId, organization.MspAccountId);
            return OrganizationDeletionResult.Deleted;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.RestrictViolation })
        {
            // A domain was added concurrently (the foreign key restricts the delete).
            dbContext.ChangeTracker.Clear();
            return OrganizationDeletionResult.HasDomains;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Organization {OrganizationId} {Change} by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogChanged(ILogger logger, Guid organizationId, string change, Guid? actorId, Guid mspAccountId);
}
