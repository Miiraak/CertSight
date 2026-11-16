namespace CertSight.Web.Security;

public static class AuthorizationPolicies
{
    public const string RequireMspAdmin = nameof(RequireMspAdmin);

    public const string RequireMspOperator = nameof(RequireMspOperator);

    /// <summary>Resource-based: authorize with the organization identifier (<see cref="Guid"/>) as resource.</summary>
    public const string RequireOrganizationAccess = nameof(RequireOrganizationAccess);
}
