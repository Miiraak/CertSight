using CertSight.Infrastructure.Identity;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;

namespace CertSight.Web.Components.Account;

internal static class IdentityEndpointRouteBuilderExtensions
{
    /// <summary>Endpoints used by the account components that cannot be Razor components.</summary>
    public static IEndpointConventionBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var accountGroup = endpoints.MapGroup("/Account");

        // The antiforgery middleware only records the validation result; endpoints that bind
        // no form must check it themselves.
        accountGroup.MapPost("/Logout", async Task<Results<RedirectHttpResult, BadRequest>> (
            HttpContext context, IAntiforgery antiforgery, SignInManager<AppUser> signInManager) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                return TypedResults.BadRequest();
            }

            await signInManager.SignOutAsync();
            return TypedResults.LocalRedirect("~/Account/Login");
        });

        return accountGroup;
    }
}
