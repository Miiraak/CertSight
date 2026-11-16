namespace CertSight.Core.Tenancy;

/// <summary>
/// Grants a client user access to an organization.
/// </summary>
public sealed class OrganizationMembership : ITenantOwned
{
    public OrganizationMembership(Guid mspAccountId, Guid appUserId, Guid organizationId)
    {
        MspAccountId = Validate.Id(mspAccountId);
        AppUserId = Validate.Id(appUserId);
        OrganizationId = Validate.Id(organizationId);
    }

    public Guid MspAccountId { get; private set; }

    public Guid AppUserId { get; private set; }

    public Guid OrganizationId { get; private set; }
}
