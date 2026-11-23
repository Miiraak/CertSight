using CertSight.Core.Tenancy;
using CertSight.Infrastructure;
using CertSight.Web.Components.Account;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CertSight.Web.Security;

internal static class SecurityServiceCollectionExtensions
{
    /// <summary>
    /// How often sessions are checked against the user's security stamp and status: a disabled user,
    /// or one whose password changed elsewhere, is signed out within this delay.
    /// </summary>
    public static readonly TimeSpan SessionValidationInterval = TimeSpan.FromMinutes(1);

    /// <summary>Identity sign-in, cookies, authorization policies (docs/security.md §5) and tenant of circuits.</summary>
    public static IServiceCollection AddCertSightSecurity(this IServiceCollection services)
    {
        services.AddOptions<RegistrationOptions>().BindConfiguration(RegistrationOptions.SectionName);
        services.AddSingleton<RegistrationAvailability>();

        services.AddCascadingAuthenticationState();
        services.AddScoped<IdentityRedirectManager>();
        services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.AddCertSightIdentity()
            .AddSignInManager<CertSightSignInManager>()
            .AddErrorDescriber<FrenchIdentityErrorDescriber>();
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = SessionValidationInterval);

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
            .AddPolicy(AuthorizationPolicies.RequireServerAdmin, policy => policy
                .RequireRole(Roles.MspAdmin)
                .AddRequirements(new ServerAdminRequirement()))
            .AddPolicy(AuthorizationPolicies.RequireOrganizationAccess, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new OrganizationAccessRequirement()));
        services.AddSingleton<IAuthorizationHandler, OrganizationAccessHandler>();
        services.AddSingleton<IAuthorizationHandler, ServerAdminHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<CircuitHandler, TenantCircuitHandler>());

        return services;
    }
}
