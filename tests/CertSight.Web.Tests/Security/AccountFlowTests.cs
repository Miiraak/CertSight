using System.Net;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Tests;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Web.Tests.Security;

[Trait("Category", "Integration")]
public sealed class AccountFlowTests
{
    private const string Email = "admin@contoso.ch";
    private const string Password = "Correct-Horse-42";

    [Fact]
    public async Task RegistrationCreatesMspAccountWithSignedInAdministrator()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateHttpsClient();

        using var response = await FormClient.RegisterAsync(client, "Contoso IT", Email, Password, cancellationToken);
        using var home = await client.GetAsync("/", cancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        Assert.Contains(Email, WebUtility.HtmlDecode(await home.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);

        await using var context = database.CreateContext();
        var account = await context.MspAccounts.SingleAsync(cancellationToken);
        var user = await context.Users.SingleAsync(cancellationToken);
        var role = await context.UserRoles
            .Where(ur => ur.UserId == user.Id)
            .Join(context.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name)
            .SingleAsync(cancellationToken);
        Assert.Equal(("Contoso IT", account.Id, Email, Roles.MspAdmin), (account.Name, user.MspAccountId, user.Email, role));
    }

    [Fact]
    public async Task AuthenticationAndAntiforgeryCookiesAreSecureAndHttpOnly()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateHttpsClient();

        using var form = await client.GetAsync("/Account/Register", cancellationToken);
        using var response = await FormClient.RegisterAsync(client, "Contoso IT", Email, Password, cancellationToken);

        var cookies = form.Headers.GetValues("Set-Cookie").Concat(response.Headers.GetValues("Set-Cookie")).ToList();
        Assert.Contains(cookies, c => c.StartsWith(".AspNetCore.Antiforgery.", StringComparison.Ordinal));
        Assert.Contains(cookies, c => c.StartsWith(".AspNetCore.Identity.Application=", StringComparison.Ordinal));
        Assert.All(cookies, cookie =>
        {
            var attributes = cookie.ToLowerInvariant();
            Assert.Contains("; secure", attributes, StringComparison.Ordinal);
            Assert.Contains("; httponly", attributes, StringComparison.Ordinal);
            Assert.Contains("; samesite=", attributes, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("203.0.113.1", false)]
    public async Task ForwardedHttpsIsAcceptedOnlyFromLocalProxies(string remoteAddress, bool trusted)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        var response = await factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(remoteAddress);
            context.Request.Scheme = "http";
            context.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost");
            context.Request.Path = "/Account/Register";
            context.Request.Headers["X-Forwarded-Proto"] = "https";
        }, cancellationToken);

        Assert.Equal(trusted ? (int)HttpStatusCode.OK : (int)HttpStatusCode.InternalServerError, response.Response.StatusCode);
    }

    [Fact]
    public async Task RegistrationRejectsShortPasswordWithoutCreatingAnything()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateHttpsClient();

        using var response = await FormClient.RegisterAsync(client, "Contoso IT", Email, "Short-pw-11", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("au moins 12 caractères", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        await using var context = database.CreateContext();
        Assert.False(await context.MspAccounts.AnyAsync(cancellationToken));
    }

    [Fact]
    public async Task RegistrationWithExistingEmailRollsBackMspAccount()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var first = factory.CreateHttpsClient();
        using var second = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(first, "Contoso IT", Email, Password, cancellationToken)).Dispose();

        using var response = await FormClient.RegisterAsync(second, "Fabrikam", Email, Password, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("déjà utilisée", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        await using var context = database.CreateContext();
        Assert.Equal("Contoso IT", (await context.MspAccounts.SingleAsync(cancellationToken)).Name);
    }

    [Fact]
    public async Task RegistrationClosesOnceTheFirstMspAccountExists()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString, publicRegistration: false);
        using var first = factory.CreateHttpsClient();
        using var visitor = factory.CreateHttpsClient();
        var loginBefore = await visitor.GetStringAsync("/Account/Login", cancellationToken);

        (await FormClient.RegisterAsync(first, "Contoso IT", Email, Password, cancellationToken)).Dispose();
        using var page = await visitor.GetAsync("/Account/Register", cancellationToken);
        var loginAfter = await visitor.GetStringAsync("/Account/Login", cancellationToken);

        Assert.Contains("Account/Register", loginBefore, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        Assert.DoesNotContain("Account/Register", loginAfter, StringComparison.Ordinal);
        await using var context = database.CreateContext();
        Assert.Equal("Contoso IT", (await context.MspAccounts.SingleAsync(cancellationToken)).Name);
    }

    [Fact]
    public async Task UserCanLogOutAndLogInAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(client, "Contoso IT", Email, Password, cancellationToken)).Dispose();

        using var logout = await FormClient.LogoutAsync(client, cancellationToken);
        using var afterLogout = await client.GetAsync("/", cancellationToken);
        using var login = await FormClient.LoginAsync(client, Email, Password, cancellationToken);
        using var afterLogin = await client.GetAsync("/", cancellationToken);

        Assert.Equal("/Account/Login", FormClient.RedirectPath(logout));
        Assert.Equal(HttpStatusCode.Redirect, afterLogout.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/", FormClient.RedirectPath(login));
        Assert.Equal(HttpStatusCode.OK, afterLogin.StatusCode);
    }

    [Fact]
    public async Task LogoutRequiresAntiforgeryToken()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(client, "Contoso IT", Email, Password, cancellationToken)).Dispose();
        using var content = new FormUrlEncodedContent([]);

        using var logout = await client.PostAsync("/Account/Logout", content, cancellationToken);
        using var home = await client.GetAsync("/", cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, logout.StatusCode);
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
    }

    [Fact]
    public async Task FiveFailedLoginsLockTheAccountForFifteenMinutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using (var registration = factory.CreateHttpsClient())
        {
            (await FormClient.RegisterAsync(registration, "Contoso IT", Email, Password, cancellationToken)).Dispose();
        }

        using var client = factory.CreateHttpsClient();
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var failed = await FormClient.LoginAsync(client, Email, "Wrong-password-0", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, failed.StatusCode);
        }

        using var fifth = await FormClient.LoginAsync(client, Email, "Wrong-password-0", cancellationToken);
        using var correct = await FormClient.LoginAsync(client, Email, Password, cancellationToken);

        Assert.Equal("/Account/Lockout", FormClient.RedirectPath(fifth));
        Assert.Equal("/Account/Lockout", FormClient.RedirectPath(correct));
        await using var context = database.CreateContext();
        var lockoutEnd = (await context.Users.SingleAsync(cancellationToken)).LockoutEnd;
        Assert.NotNull(lockoutEnd);
        Assert.InRange(lockoutEnd.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));
    }
}
