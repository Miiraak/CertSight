using CertSight.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;

namespace CertSight.Web.Security;

internal static class PasswordChangeApplicationBuilderExtensions
{
    public const string ChangePasswordPath = "/Account/ChangePassword";

    private const string LogoutPath = "/Account/Logout";

    /// <summary>
    /// Sends a user who must replace the password chosen by an administrator to the change password page,
    /// whatever protected endpoint they request. Anonymous endpoints (static assets, login, errors) and
    /// logout stay reachable.
    /// </summary>
    public static IApplicationBuilder UseRequiredPasswordChange(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            if (context.User.HasClaim(CertSightClaimTypes.MustChangePassword, "true")
                && context.GetEndpoint() is { } endpoint
                && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
                && !context.Request.Path.Equals(ChangePasswordPath, StringComparison.OrdinalIgnoreCase)
                && !context.Request.Path.Equals(LogoutPath, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Redirect(ChangePasswordPath);
                return Task.CompletedTask;
            }

            return next(context);
        });
}
