using System.Security.Claims;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CertSight.Web.Security;

/// <summary>
/// MSP roles access the organizations of their MSP account; <see cref="Roles.ClientUser"/> only those of its memberships.
/// </summary>
internal sealed class OrganizationAccessHandler(IServiceScopeFactory scopeFactory, IOptions<IdentityOptions> identityOptions)
    : AuthorizationHandler<OrganizationAccessRequirement, Guid>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, OrganizationAccessRequirement requirement, Guid resource)
    {
        var user = context.User;
        if (!TryGetGuid(user, CertSightClaimTypes.MspAccountId, out var mspAccountId)
            || !TryGetGuid(user, identityOptions.Value.ClaimsIdentity.UserIdClaimType, out var userId))
        {
            return;
        }

        // Own scope: an interactive circuit's DbContext may be in use by the calling component.
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();

        var allowed = false;
        if (user.IsInRole(Roles.MspAdmin) || user.IsInRole(Roles.MspOperator))
        {
            allowed = await dbContext.Organizations
                .AnyAsync(o => o.Id == resource && o.MspAccountId == mspAccountId);
        }
        else if (user.IsInRole(Roles.ClientUser))
        {
            allowed = await dbContext.OrganizationMemberships
                .AnyAsync(m => m.OrganizationId == resource && m.AppUserId == userId && m.MspAccountId == mspAccountId);
        }

        if (allowed)
        {
            context.Succeed(requirement);
        }
    }

    private static bool TryGetGuid(ClaimsPrincipal user, string claimType, out Guid value) =>
        Guid.TryParse(user.FindFirstValue(claimType), out value);
}
