using System.Net;
using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
        using var pruneWithoutConfirmation = await FormClient.SubmitAsync(owner, "/admin/server", "worker-prune", [], cancellationToken);
        using var prune = await FormClient.SubmitAsync(owner, "/admin/server", "worker-prune",
            [new("ConfirmPrune", "true")], cancellationToken);
        using var diagnostics = await FormClient.SubmitAsync(owner, "/admin/server", "server-diagnostics", [], cancellationToken);

        Assert.Contains("Jamais démarré", page, StringComparison.Ordinal);
        Assert.Contains("data-server-auto-refresh", page, StringComparison.Ordinal);
        Assert.DoesNotContain("http-equiv=\"refresh\"", page, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("/admin/server", FormClient.RedirectPath(pause));
        Assert.Contains("Surveillance automatique", paused, StringComparison.Ordinal);
        Assert.Contains("Confirmez la purge", WebUtility.HtmlDecode(await pruneWithoutConfirmation.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        await using var context = database.CreateContext();
        var control = await context.WorkerControls.SingleAsync(cancellationToken);
        Assert.True(control.IsPaused);
        Assert.NotNull(control.CycleRequestedAt);
        Assert.NotNull(control.RestartRequestedAt);
        Assert.NotNull(control.PruneRequestedAt);
        Assert.Contains("Base de données", WebUtility.HtmlDecode(await diagnostics.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        using var resume = await FormClient.SubmitAsync(owner, "/admin/server", "worker-resume", [], cancellationToken);
        Assert.Equal("/admin/server", FormClient.RedirectPath(resume));
        await context.Entry(control).ReloadAsync(cancellationToken);
        Assert.False(control.IsPaused);
    }

    [Fact]
    public async Task ConcurrentFirstWorkerOrdersAreAllRecorded()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var owner = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner MSP", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();

        var responses = await Task.WhenAll(
            FormClient.SubmitAsync(owner, "/admin/server", "worker-pause", [], cancellationToken),
            FormClient.SubmitAsync(owner, "/admin/server", "worker-cycle", [], cancellationToken),
            FormClient.SubmitAsync(owner, "/admin/server", "worker-prune",
                [new("ConfirmPrune", "true")], cancellationToken),
            FormClient.SubmitAsync(owner, "/admin/server", "worker-restart", [], cancellationToken));
        foreach (var response in responses)
        {
            using (response)
            {
                Assert.Equal("/admin/server", FormClient.RedirectPath(response));
            }
        }

        await using var context = database.CreateContext();
        var control = await context.WorkerControls.SingleAsync(cancellationToken);
        Assert.True(control.IsPaused);
        Assert.NotNull(control.CycleRequestedAt);
        Assert.NotNull(control.PruneRequestedAt);
        Assert.NotNull(control.RestartRequestedAt);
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
    public async Task PrivateNetworkOptionRequiresOwnerAndExplicitConfirmation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var owner = factory.CreateHttpsClient();
        using var otherMsp = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner MSP", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();
        (await FormClient.RegisterAsync(otherMsp, "Other MSP", "admin@other.ch", TestUsers.Password, cancellationToken)).Dispose();

        var policy = factory.Services.GetRequiredService<ServerNetworkPolicy>();
        var otherSettings = await otherMsp.GetStringAsync("/settings", cancellationToken);
        using var noConfirmation = await FormClient.SubmitAsync(owner, "/settings", "network-private-enable", [], cancellationToken);
        Assert.False(await policy.AllowsPrivateAddressesAsync(cancellationToken));
        using var forbidden = await FormClient.SubmitAsync(otherMsp, "/settings", "network-private-enable",
            [new("ConfirmPrivateAccess", "true")], cancellationToken);
        Assert.False(await policy.AllowsPrivateAddressesAsync(cancellationToken));
        using var enabled = await FormClient.SubmitAsync(owner, "/settings", "network-private-enable",
            [new("ConfirmPrivateAccess", "true")], cancellationToken);
        Assert.True(await policy.AllowsPrivateAddressesAsync(cancellationToken));
        using var disabled = await FormClient.SubmitAsync(owner, "/settings", "network-private-disable", [], cancellationToken);

        Assert.DoesNotContain("Accès aux réseaux privés", otherSettings, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, noConfirmation.StatusCode);
        Assert.Contains("Confirmez le risque", WebUtility.HtmlDecode(await noConfirmation.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        Assert.InRange((int)forbidden.StatusCode, 400, 499);
        Assert.Equal("/settings", FormClient.RedirectPath(enabled));
        Assert.Equal("/settings", FormClient.RedirectPath(disabled));
        Assert.False(await policy.AllowsPrivateAddressesAsync(cancellationToken));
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
