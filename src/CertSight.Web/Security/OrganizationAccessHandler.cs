using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Web.Security;

/// <summary>
/// Grants access to an organization visible through the tenant query filters: those of the user's MSP account
/// for MSP roles, only those of its memberships for <see cref="Roles.ClientUser"/>.
/// </summary>
internal sealed class OrganizationAccessHandler(IServiceScopeFactory scopeFactory)
    : AuthorizationHandler<OrganizationAccessRequirement, Guid>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, OrganizationAccessRequirement requirement, Guid resource)
    {
        // Own scope: an interactive circuit's DbContext may be in use by the calling component.
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetUser(context.User);
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();

        if (await dbContext.Organizations.AnyAsync(o => o.Id == resource))
        {
            context.Succeed(requirement);
        }
    }
}
