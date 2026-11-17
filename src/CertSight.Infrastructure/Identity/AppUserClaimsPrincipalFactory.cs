using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Identity;

/// <summary>
/// Adds the user's <see cref="AppUser.MspAccountId"/> and, if needed, <see cref="AppUser.MustChangePassword"/>
/// to the authentication cookie.
/// </summary>
internal sealed class AppUserClaimsPrincipalFactory(
    UserManager<AppUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser, IdentityRole<Guid>>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(CertSightClaimTypes.MspAccountId, user.MspAccountId.ToString("D", CultureInfo.InvariantCulture)));
        if (user.MustChangePassword)
        {
            identity.AddClaim(new Claim(CertSightClaimTypes.MustChangePassword, "true"));
        }

        return identity;
    }
}
