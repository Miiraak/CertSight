using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CertSight.Infrastructure.Tests.Monitoring;

[Trait("Category", "Integration")]
public sealed class DomainMonitorCreationTests
{
    [Fact]
    public async Task CreatingDomainAndChangingSettingsConfigureOnlyItsAccountsMonitors()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var accountA = new MspAccount("MSP A", DateTimeOffset.UtcNow);
        var accountB = new MspAccount("MSP B", DateTimeOffset.UtcNow);
        var organizationA = new Organization(accountA.Id, "Client A");
        var organizationB = new Organization(accountB.Id, "Client B");
        await using (var context = database.CreateContext())
        {
            context.AddRange(accountA, accountB, organizationA, organizationB);
            await context.SaveChangesAsync(cancellationToken);
        }

        var tenantA = TestTenant.For(accountA.Id, Guid.NewGuid(), Roles.MspAdmin);
        var tenantB = TestTenant.For(accountB.Id, Guid.NewGuid(), Roles.MspAdmin);
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await using (var context = database.CreateContext(tenantA))
        {
            var service = new DomainService(context, tenantA, new PublicSuffixList(), new FixedTime(now), NullLogger<DomainService>.Instance);
            Assert.Equal(DomainOperationStatus.Succeeded, (await service.CreateAsync(organizationA.Id, "www.client.ch", 443, cancellationToken)).Status);
            var monitors = await context.DomainMonitors.ToDictionaryAsync(m => m.Kind, cancellationToken);
            Assert.Equal(4, monitors.Count);
            Assert.Equal((360, true, now), (monitors[CheckKinds.Ssl].IntervalMinutes, monitors[CheckKinds.Ssl].IsEnabled, monitors[CheckKinds.Ssl].NextRunAt));
            Assert.False(monitors[CheckKinds.Http].IsEnabled);
            Assert.Equal(360, monitors[CheckKinds.Dns].IntervalMinutes);
            Assert.Equal(1440, monitors[CheckKinds.Registration].IntervalMinutes);
        }

        await using (var context = database.CreateContext(tenantB))
        {
            var service = new DomainService(context, tenantB, new PublicSuffixList(), new FixedTime(now), NullLogger<DomainService>.Instance);
            Assert.Equal(DomainOperationStatus.Succeeded, (await service.CreateAsync(organizationB.Id, "www.client.ch", 443, cancellationToken)).Status);
        }

        await using (var context = database.CreateContext(tenantA))
        {
            var settings = new MonitoringSettingsService(context, tenantA, TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance);
            await settings.SaveAsync(new(60, true, false, true), cancellationToken);
            var monitors = await context.DomainMonitors.ToDictionaryAsync(m => m.Kind, cancellationToken);
            Assert.Equal((60, true), (monitors[CheckKinds.Ssl].IntervalMinutes, monitors[CheckKinds.Ssl].IsEnabled));
            Assert.Equal((60, false), (monitors[CheckKinds.Dns].IntervalMinutes, monitors[CheckKinds.Dns].IsEnabled));
            Assert.Equal((1440, true), (monitors[CheckKinds.Registration].IntervalMinutes, monitors[CheckKinds.Registration].IsEnabled));
            var service = new DomainService(context, tenantA, new PublicSuffixList(), new FixedTime(now), NullLogger<DomainService>.Instance);
            Assert.Equal(DomainOperationStatus.Succeeded, (await service.CreateAsync(organizationA.Id, "api.client.ch", 443, cancellationToken)).Status);
            Assert.Equal(8, await context.DomainMonitors.CountAsync(cancellationToken));
            Assert.Equal(2, await context.DomainMonitors.CountAsync(m => m.Kind == CheckKinds.Dns && !m.IsEnabled && m.IntervalMinutes == 60, cancellationToken));
        }

        await using (var context = database.CreateContext(tenantB))
        {
            var monitors = await context.DomainMonitors.ToDictionaryAsync(m => m.Kind, cancellationToken);
            Assert.Equal((360, true), (monitors[CheckKinds.Dns].IntervalMinutes, monitors[CheckKinds.Dns].IsEnabled));
        }
    }

    [Fact]
    public async Task ConcurrentCreationAndSettingsChangesLeaveMonitorsConsistent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var account = new MspAccount("MSP", DateTimeOffset.UtcNow);
        var organization = new Organization(account.Id, "Client");
        await using (var context = database.CreateContext())
        {
            context.AddRange(account, organization);
            await context.SaveChangesAsync(cancellationToken);
        }

        var tenant = TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using var createContext = database.CreateContext(tenant);
        await using var settingsContext = database.CreateContext(tenant);
        var domains = new DomainService(createContext, tenant, new PublicSuffixList(), TimeProvider.System, NullLogger<DomainService>.Instance);
        var settings = new MonitoringSettingsService(settingsContext, tenant, TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance);
        await Task.WhenAll(
            domains.CreateAsync(organization.Id, "www.client.ch", 443, cancellationToken),
            settings.SaveAsync(new(60, true, false, true), cancellationToken));

        await using var verify = database.CreateContext(tenant);
        var monitors = await verify.DomainMonitors.ToDictionaryAsync(m => m.Kind, cancellationToken);
        Assert.Equal(4, monitors.Count);
        Assert.Equal((60, true), (monitors[CheckKinds.Ssl].IntervalMinutes, monitors[CheckKinds.Ssl].IsEnabled));
        Assert.Equal((60, false), (monitors[CheckKinds.Dns].IntervalMinutes, monitors[CheckKinds.Dns].IsEnabled));
        Assert.Equal((1440, true), (monitors[CheckKinds.Registration].IntervalMinutes, monitors[CheckKinds.Registration].IsEnabled));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
