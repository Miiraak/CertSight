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
    public async Task ServerConsoleOrdersReachTheWorker()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var owner = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner MSP", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();

        var page = WebUtility.HtmlDecode(await owner.GetStringAsync("/admin/server", cancellationToken));
        using var pause = await FormClient.SubmitAsync(owner, "/admin/server", "worker-pause", [], cancellationToken);
        var paused = WebUtility.HtmlDecode(await owner.GetStringAsync("/", cancellationToken));
        using var cycle = await FormClient.SubmitAsync(owner, "/admin/server", "worker-cycle", [], cancellationToken);
        using var restart = await FormClient.SubmitAsync(owner, "/admin/server", "worker-restart", [], cancellationToken);
        using var diagnostics = await FormClient.SubmitAsync(owner, "/admin/server", "server-diagnostics", [], cancellationToken);

        Assert.Contains("Jamais démarré", page, StringComparison.Ordinal);
        Assert.Equal("/admin/server", FormClient.RedirectPath(pause));
        Assert.Contains("Surveillance automatique", paused, StringComparison.Ordinal);
        await using var context = database.CreateContext();
        var control = await context.WorkerControls.SingleAsync(cancellationToken);
        Assert.True(control.IsPaused);
        Assert.NotNull(control.CycleRequestedAt);
        Assert.NotNull(control.RestartRequestedAt);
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
        using var open = await FormClient.SubmitAsync(owner, "/admin/server", "registration-open", [], cancellationToken);
        using var second = await FormClient.RegisterAsync(visitor, "Other MSP", "admin@other.ch", TestUsers.Password, cancellationToken);
        using var close = await FormClient.SubmitAsync(owner, "/admin/server", "registration-close", [], cancellationToken);
        using var closedAgain = await laterVisitor.GetAsync("/Account/Register", cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, closed.StatusCode);
        Assert.Equal("/admin/server", FormClient.RedirectPath(open));
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Equal("/admin/server", FormClient.RedirectPath(close));
        Assert.Equal(HttpStatusCode.NotFound, closedAgain.StatusCode);
        await using var context = database.CreateContext();
        Assert.Equal(2, await context.MspAccounts.CountAsync(cancellationToken));
        Assert.False((await context.ServerSettings.SingleAsync(cancellationToken)).PublicRegistrationEnabled);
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
