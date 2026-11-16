namespace CertSight.Core.Tenancy;

/// <summary>
/// Entity belonging to an MSP account. Used by tenant query filters and isolation checks.
/// </summary>
public interface ITenantOwned
{
    Guid MspAccountId { get; }
}
