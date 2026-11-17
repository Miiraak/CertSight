namespace CertSight.Core.Tenancy;

/// <summary>
/// Tenant of the current user, applied by the global query filters on <see cref="ITenantOwned"/> entities.
/// Without a tenant (anonymous user, Worker), tenant-owned data is not accessible.
/// </summary>
public interface ITenantContext
{
    /// <summary>MSP account of the current user; <see langword="null"/> without a tenant.</summary>
    Guid? MspAccountId { get; }

    /// <summary>Current user; <see langword="null"/> without a tenant.</summary>
    Guid? UserId { get; }

    /// <summary>
    /// Accessible organizations: all those of the MSP account for <see cref="Roles.MspAdmin"/> and
    /// <see cref="Roles.MspOperator"/>; otherwise only those of the user's <see cref="OrganizationMembership"/>.
    /// </summary>
    bool IsRestrictedToMemberships { get; }
}
