using CertSight.Core.Tenancy;
using CertSight.Infrastructure;
using CertSight.Web.Components.Account;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;

namespace CertSight.Web.Security;

internal static class SecurityServiceCollectionExtensions
{
    /// <summary>Identity sign-in, cookies and authorization policies (docs/security.md §5).</summary>
    public static IServiceCollection AddCertSightSecurity(this IServiceCollection services)
    {
        services.AddOptions<RegistrationOptions>().BindConfiguration(RegistrationOptions.SectionName);

        services.AddCascadingAuthenticationState();
        services.AddScoped<IdentityRedirectManager>();
        services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.AddCertSightIdentity()
            .AddSignInManager()
            .AddErrorDescriber<FrenchIdentityErrorDescriber>();

        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/Account/Login";
            options.AccessDeniedPath = "/Account/AccessDenied";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });
        services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(AuthorizationPolicies.RequireMspAdmin, policy => policy.RequireRole(Roles.MspAdmin))
            .AddPolicy(AuthorizationPolicies.RequireMspOperator, policy => policy.RequireRole(Roles.MspAdmin, Roles.MspOperator))
            .AddPolicy(AuthorizationPolicies.RequireOrganizationAccess, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new OrganizationAccessRequirement()));
        services.AddSingleton<IAuthorizationHandler, OrganizationAccessHandler>();

        return services;
    }
}
