using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CertSight.Infrastructure.Tests.Monitoring;

[Trait("Category", "Integration")]
public sealed class LocalAdministrationTests
{
    [Fact]
    public async Task ConcurrentLocalWorkerOrdersArePreservedWithoutAWebUser()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await Task.WhenAll(
            OrderAsync(control => control.PauseAsync(null, cancellationToken)),
            OrderAsync(control => control.RequestCycleAsync(null, cancellationToken)),
            OrderAsync(control => control.RequestPruneAsync(null, cancellationToken)),
            OrderAsync(control => control.RequestRestartAsync(null, cancellationToken)));

        await using var context = database.CreateContext();
        var orders = await context.WorkerControls.SingleAsync(cancellationToken);
        Assert.True(orders.IsPaused);
        Assert.NotNull(orders.CycleRequestedAt);
        Assert.NotNull(orders.PruneRequestedAt);
        Assert.NotNull(orders.RestartRequestedAt);

        var service = new WorkerControlService(context, TimeProvider.System, NullLogger<WorkerControlService>.Instance);
        await service.ResumeAsync(null, cancellationToken);
        await context.Entry(orders).ReloadAsync(cancellationToken);
        Assert.False(orders.IsPaused);

        async Task OrderAsync(Func<WorkerControlService, Task> action)
        {
            await using var db = database.CreateContext();
            await action(new(db, TimeProvider.System, NullLogger<WorkerControlService>.Instance));
        }
    }

    [Fact]
    public async Task LocalNetworkPolicyIsSharedWithoutRequiringAMspIdentity()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using (var context = database.CreateContext())
        {
            var service = new ServerSettingsService(context, TimeProvider.System, NullLogger<ServerSettingsService>.Instance);
            await service.SetAllowPrivateAddressesAsync(true, null, cancellationToken);
        }

        await using var reader = database.CreateContext();
        var settings = new ServerSettingsService(reader, TimeProvider.System, NullLogger<ServerSettingsService>.Instance);
        Assert.True(await settings.AllowsPrivateAddressesAsync(false, cancellationToken));
        await settings.SetAllowPrivateAddressesAsync(false, null, cancellationToken);
        Assert.False(await settings.AllowsPrivateAddressesAsync(true, cancellationToken));
    }
}
