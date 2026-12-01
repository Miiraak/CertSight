using System.Net;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CertSight.Web.Tests.Security;

[Trait("Category", "Integration")]
public sealed class LocalAdministrationBoundaryTests
{
    [Theory]
    [InlineData("/admin/server/certificate")]
    [InlineData("/admin/server/certificate/download")]
    public async Task CertificateAdministrationIsNotExposedEvenToTheOwner(string path)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var owner = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();

        using var get = await owner.GetAsync(path, cancellationToken);
        using var post = await FormClient.SubmitAsync(owner, path, "generate-certificate",
            [new("Input.Hosts", "localhost"), new("Input.ValidityDays", "30"), new("Input.ConfirmReplacement", "true")],
            cancellationToken, tokenPath: "/settings");

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.InRange((int)post.StatusCode, 400, 499);
    }

    [Fact]
    public async Task ForgedWebOrdersCannotChangeWorkerOrNetworkPolicy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var owner = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();

        foreach (var path in new[] { "/admin/server", "/settings" })
        {
            var html = await owner.GetStringAsync(path, cancellationToken);
            foreach (var handler in new[] { "worker-pause", "worker-resume", "worker-cycle", "worker-prune", "worker-restart",
                "network-private-enable", "network-private-disable" })
            {
                Assert.DoesNotContain(handler, html, StringComparison.Ordinal);
                using var response = await FormClient.SubmitAsync(owner, path, handler,
                    [new("ConfirmPrivateAccess", "true")], cancellationToken);
                Assert.InRange((int)response.StatusCode, 400, 499);
            }

            Assert.DoesNotContain("admin/server/certificate", html, StringComparison.Ordinal);
        }

        await using var context = database.CreateContext();
        Assert.Empty(await context.WorkerControls.ToListAsync(cancellationToken));
        Assert.Null((await context.ServerSettings.SingleAsync(cancellationToken)).AllowPrivateAddressesOverride);
        Assert.False(await factory.Services.GetRequiredService<ServerNetworkPolicy>().AllowsPrivateAddressesAsync(cancellationToken));
    }
}
