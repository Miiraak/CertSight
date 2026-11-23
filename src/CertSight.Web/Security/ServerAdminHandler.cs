using System.Security.Claims;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Web.Security;

internal sealed class ServerAdminHandler(IServiceScopeFactory scopeFactory) : AuthorizationHandler<ServerAdminRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ServerAdminRequirement requirement)
    {
        if (!context.User.IsInRole(Roles.MspAdmin)
            || !Guid.TryParse(context.User.FindFirstValue(CertSightClaimTypes.MspAccountId), out var accountId))
        {
            return;
        }

        // Own scope: an interactive circuit's DbContext may be in use by the calling component.
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
        var owner = await dbContext.MspAccounts
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => a.Id)
            .FirstOrDefaultAsync();
        if (owner == accountId)
        {
            context.Succeed(requirement);
        }
    }
}
