using System.Net;
using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Tests;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Web.Tests.Security;

[Trait("Category", "Integration")]
public sealed class ServerAdminTests
{
    [Fact]
    public async Task OnlyAdministratorsOfTheOwningAccountReachTheServerConsole()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var owner = factory.CreateHttpsClient();
        using var otherMsp = factory.CreateHttpsClient();
        using var operatorOfOwner = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner MSP", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();
        (await FormClient.RegisterAsync(otherMsp, "Other MSP", "admin@other.ch", TestUsers.Password, cancellationToken)).Dispose();
        await using (var context = database.CreateContext())
        {
            var ownerAccountId = (await context.MspAccounts.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).FirstAsync(cancellationToken)).Id;
            await TestUsers.CreateAsync(factory, ownerAccountId, "operator@owner.ch", Roles.MspOperator);
        }

        (await FormClient.LoginAsync(operatorOfOwner, "operator@owner.ch", TestUsers.Password, cancellationToken)).Dispose();

        using var ownerPage = await owner.GetAsync("/admin/server", cancellationToken);
        using var otherPage = await otherMsp.GetAsync("/admin/server", cancellationToken);
        using var operatorPage = await operatorOfOwner.GetAsync("/admin/server", cancellationToken);
        var ownerMenu = await owner.GetStringAsync("/", cancellationToken);
        var otherMenu = await otherMsp.GetStringAsync("/", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, ownerPage.StatusCode);
        Assert.Equal("/Account/AccessDenied", FormClient.RedirectPath(otherPage));
        Assert.Equal("/Account/AccessDenied", FormClient.RedirectPath(operatorPage));
        Assert.Contains("admin/server", ownerMenu, StringComparison.Ordinal);
        Assert.DoesNotContain("admin/server", otherMenu, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServiceStatusShowsOnlySummaryAndDiagnostics()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var owner = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner MSP", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();

        var page = WebUtility.HtmlDecode(await owner.GetStringAsync("/admin/server", cancellationToken));
        using var diagnostics = await FormClient.SubmitAsync(owner, "/admin/server", "server-diagnostics", [], cancellationToken);

        Assert.Contains("Jamais démarré", page, StringComparison.Ordinal);
        Assert.Contains("data-server-auto-refresh", page, StringComparison.Ordinal);
        Assert.DoesNotContain("http-equiv=\"refresh\"", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Mémoire du Web", page, StringComparison.Ordinal);
        Assert.Contains("CertSight-Serveur.exe", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Migrations", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Hôte / version", page, StringComparison.Ordinal);
        Assert.Contains("Base de données", WebUtility.HtmlDecode(await diagnostics.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerAdministratorOpensAndClosesMspRegistration()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString, publicRegistration: false);
        using var owner = factory.CreateHttpsClient();
        using var visitor = factory.CreateHttpsClient();
        using var laterVisitor = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner MSP", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();

        using var closed = await visitor.GetAsync("/Account/Register", cancellationToken);
        using var open = await FormClient.SubmitAsync(owner, "/settings", "registration-open", [], cancellationToken);
        using var second = await FormClient.RegisterAsync(visitor, "Other MSP", "admin@other.ch", TestUsers.Password, cancellationToken);
        using var close = await FormClient.SubmitAsync(owner, "/settings", "registration-close", [], cancellationToken);
        using var closedAgain = await laterVisitor.GetAsync("/Account/Register", cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, closed.StatusCode);
        Assert.Equal("/settings", FormClient.RedirectPath(open));
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Equal("/settings", FormClient.RedirectPath(close));
        Assert.Equal(HttpStatusCode.NotFound, closedAgain.StatusCode);
        await using var context = database.CreateContext();
        Assert.Equal(2, await context.MspAccounts.CountAsync(cancellationToken));
        Assert.False((await context.ServerSettings.SingleAsync(cancellationToken)).PublicRegistrationEnabled);
    }

    [Fact]
    public async Task OwnerCanOverrideDisabledRegistrationFromSettings()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using (var setup = new CertSightWebApplicationFactory(database.ConnectionString, publicRegistration: false))
        {
            using var initialOwner = setup.CreateHttpsClient();
            (await FormClient.RegisterAsync(initialOwner, "Owner MSP", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();
        }

        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString, registrationEnabled: false, publicRegistration: false);
        using var owner = factory.CreateHttpsClient();
        using var visitor = factory.CreateHttpsClient();
        (await FormClient.LoginAsync(owner, "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();
        using var initiallyClosed = await visitor.GetAsync("/Account/Register", cancellationToken);
        using var enabled = await FormClient.SubmitAsync(owner, "/settings", "registration-enable", [], cancellationToken);
        using var publicAccess = await FormClient.SubmitAsync(owner, "/settings", "registration-open", [], cancellationToken);
        using var available = await visitor.GetAsync("/Account/Register", cancellationToken);
        using var disabled = await FormClient.SubmitAsync(owner, "/settings", "registration-disable", [], cancellationToken);
        using var closedAgain = await visitor.GetAsync("/Account/Register", cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, initiallyClosed.StatusCode);
        Assert.Equal("/settings", FormClient.RedirectPath(enabled));
        Assert.Equal("/settings", FormClient.RedirectPath(publicAccess));
        Assert.Equal(HttpStatusCode.OK, available.StatusCode);
        Assert.Equal("/settings", FormClient.RedirectPath(disabled));
        Assert.Equal(HttpStatusCode.NotFound, closedAgain.StatusCode);
    }

    [Fact]
    public async Task OtherMspCannotChangeServiceRegistration()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var owner = factory.CreateHttpsClient();
        using var otherMsp = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner MSP", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();
        (await FormClient.RegisterAsync(otherMsp, "Other MSP", "admin@other.ch", TestUsers.Password, cancellationToken)).Dispose();

        var otherSettings = await otherMsp.GetStringAsync("/settings", cancellationToken);
        using var forbidden = await FormClient.SubmitAsync(otherMsp, "/settings", "registration-disable", [], cancellationToken);

        Assert.DoesNotContain("registration-disable", otherSettings, StringComparison.Ordinal);
        Assert.InRange((int)forbidden.StatusCode, 400, 499);
        using var registration = await owner.GetAsync("/Account/Register", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
    }

    [Fact]
    public async Task WorkerBannerEndpointRendersTheCurrentState()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var owner = factory.CreateHttpsClient();
        using var anonymous = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner MSP", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();

        var stopped = await owner.GetStringAsync("/status/worker", cancellationToken);
        await using (var context = database.CreateContext())
        {
            var heartbeat = new WorkerHeartbeat(WorkerHeartbeat.MonitoringName);
            heartbeat.Start(DateTimeOffset.UtcNow, "host", "1.0", TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15));
            context.WorkerHeartbeats.Add(heartbeat);
            await context.SaveChangesAsync(cancellationToken);
        }

        var running = await owner.GetStringAsync("/status/worker", cancellationToken);
        var runningVisible = await owner.GetStringAsync("/status/worker?running=true", cancellationToken);
        using var denied = await anonymous.GetAsync("/status/worker", cancellationToken);

        Assert.Contains("Surveillance automatique inactive", stopped, StringComparison.Ordinal);
        Assert.DoesNotContain("Surveillance automatique inactive", running, StringComparison.Ordinal);
        Assert.Contains("Worker actif", runningVisible, StringComparison.Ordinal);
        Assert.NotEqual(HttpStatusCode.OK, denied.StatusCode);
    }
}
