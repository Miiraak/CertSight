using System.Security.Claims;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tenancy;

/// <summary>
/// Scoped tenant built from the claims of the signed-in user, set by the host for each request or circuit.
/// Fails closed: no user, or missing or malformed claims, means no tenant.
/// </summary>
public sealed class TenantContext(IOptions<IdentityOptions> identityOptions) : ITenantContext
{
    private static readonly Tenant _none = new(null, null, IsRestrictedToMemberships: true);

    private volatile Tenant _current = _none;

    public Guid? MspAccountId => _current.MspAccountId;

    public Guid? UserId => _current.UserId;

    public bool IsRestrictedToMemberships => _current.IsRestrictedToMemberships;

    public void SetUser(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        _current = user.Identity?.IsAuthenticated == true
            && Guid.TryParse(user.FindFirstValue(CertSightClaimTypes.MspAccountId), out var mspAccountId)
            && Guid.TryParse(user.FindFirstValue(identityOptions.Value.ClaimsIdentity.UserIdClaimType), out var userId)
            && mspAccountId != Guid.Empty
            && userId != Guid.Empty
                ? new Tenant(mspAccountId, userId, !user.IsInRole(Roles.MspAdmin) && !user.IsInRole(Roles.MspOperator))
                : _none;
    }

    /// <summary>Tenant of a background job (Worker): the whole MSP account, without a user.</summary>
    public void SetSystem(Guid mspAccountId)
    {
        if (mspAccountId == Guid.Empty)
        {
            throw new ArgumentException("Identifier must not be empty.", nameof(mspAccountId));
        }

        _current = new Tenant(mspAccountId, null, IsRestrictedToMemberships: false);
    }

    private sealed record Tenant(Guid? MspAccountId, Guid? UserId, bool IsRestrictedToMemberships);
}
