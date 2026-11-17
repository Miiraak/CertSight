using System.Net;
using System.Security.Claims;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Tests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CertSight.Web.Tests.Security;

public sealed class TenantContextWiringTests
{
    [Fact]
    public async Task CircuitTenantFollowsAuthenticationState()
    {
        await using var factory = new CertSightWebApplicationFactory(CertSightWebApplicationFactory.UnusedConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var authentication = (IHostEnvironmentAuthenticationStateProvider)services.GetRequiredService<AuthenticationStateProvider>();
        var tenant = services.GetRequiredService<ITenantContext>();
        var (mspAccountId, userId) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        authentication.SetAuthenticationState(Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
            [
                new(CertSightClaimTypes.MspAccountId, mspAccountId.ToString()),
                new(ClaimTypes.NameIdentifier, userId.ToString()),
                new(ClaimTypes.Role, Roles.ClientUser),
            ],
            "Test")))));

        await Assert.Single(services.GetServices<CircuitHandler>()).OnCircuitOpenedAsync(null!, TestContext.Current.CancellationToken);
        var signedIn = (tenant.MspAccountId, tenant.UserId, tenant.IsRestrictedToMemberships);
        authentication.SetAuthenticationState(Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()))));

        Assert.Equal((mspAccountId, userId, true), signedIn);
        Assert.Null(tenant.MspAccountId);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RequestTenantIsTheSignedInUser()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(
            database.ConnectionString, configureTestServices: services => services.AddSingleton<IStartupFilter, TenantProbe>());
        using var client = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(client, "Contoso IT", "admin@contoso.ch", "Correct-Horse-42", cancellationToken)).Dispose();

        var tenant = await client.GetStringAsync(TenantProbe.Path, cancellationToken);

        await using var context = database.CreateContext();
        var user = await context.Users.SingleAsync(cancellationToken);
        Assert.Equal($"{user.MspAccountId}|{user.Id}|False", tenant);
    }

    /// <summary>Reports the request's tenant, after the application's whole middleware pipeline.</summary>
    private sealed class TenantProbe : IStartupFilter
    {
        public const string Path = "/test/tenant";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Map(Path, probe => probe.Run(context =>
            {
                var tenant = context.RequestServices.GetRequiredService<ITenantContext>();
                return context.Response.WriteAsync($"{tenant.MspAccountId}|{tenant.UserId}|{tenant.IsRestrictedToMemberships}");
            }));
        };
    }
}
