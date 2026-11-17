using CertSight.Infrastructure.Tenancy;

namespace CertSight.Web.Security;

internal static class TenantApplicationBuilderExtensions
{
    /// <summary>
    /// Sets the tenant of each HTTP request from the authenticated user. Authentication runs before
    /// the application's middleware (added automatically by <see cref="WebApplication"/>).
    /// </summary>
    public static IApplicationBuilder UseTenantContext(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            context.RequestServices.GetRequiredService<TenantContext>().SetUser(context.User);
            return next(context);
        });
}
