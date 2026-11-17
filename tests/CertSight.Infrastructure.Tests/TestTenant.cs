using System.Security.Claims;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests;

internal static class TestTenant
{
    public static TenantContext None() => new(Options.Create(new IdentityOptions()));

    public static TenantContext For(Guid mspAccountId, Guid userId, string role)
    {
        var tenant = None();
        tenant.SetUser(Principal(mspAccountId.ToString(), userId.ToString(), role));
        return tenant;
    }

    /// <summary>Signed-in user carrying the claims of <see cref="AppUserClaimsPrincipalFactory"/>.</summary>
    public static ClaimsPrincipal Principal(string? mspAccountId, string? userId, string role, bool authenticated = true)
    {
        var claims = new List<Claim> { new(ClaimTypes.Role, role) };
        if (mspAccountId is not null)
        {
            claims.Add(new(CertSightClaimTypes.MspAccountId, mspAccountId));
        }

        if (userId is not null)
        {
            claims.Add(new(ClaimTypes.NameIdentifier, userId));
        }

        return new(new ClaimsIdentity(claims, authenticated ? "Test" : null));
    }
}
