using System.Reflection;
using CertSight.Web.Components.Account.Pages;
using CertSight.Web.Components.Pages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;

namespace CertSight.Web.Tests.Security;

public sealed class PageAuthorizationTests
{
    private static readonly Type[] _anonymousPages =
        [typeof(Login), typeof(Register), typeof(AccessDenied), typeof(Lockout), typeof(Error), typeof(NotFound)];

    private static IEnumerable<Type> Pages => typeof(Program).Assembly.GetTypes()
        .Where(t => t.GetCustomAttributes<RouteAttribute>().Any());

    [Fact]
    public void OnlyAllowlistedPagesAllowAnonymousAccess()
    {
        var anonymous = Pages.Where(t => t.IsDefined(typeof(AllowAnonymousAttribute), inherit: true));

        Assert.Equal(_anonymousPages.Select(t => t.FullName).Order(), anonymous.Select(t => t.FullName).Order());
    }

    [Fact]
    public void EveryOtherPageRequiresAuthorization()
    {
        var unprotected = Pages
            .Where(t => !_anonymousPages.Contains(t) && !t.IsDefined(typeof(AuthorizeAttribute), inherit: true))
            .Select(t => t.FullName);

        Assert.Empty(unprotected);
    }
}
