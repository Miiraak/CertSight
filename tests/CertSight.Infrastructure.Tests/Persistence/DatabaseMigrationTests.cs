using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CertSight.Infrastructure.Tests.Persistence;

[Trait("Category", "Integration")]
public sealed class DatabaseMigrationTests
{
    [Fact]
    public async Task MigrationsApplyToEmptyDatabase()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = TestDatabase.Create();
        await using var context = database.CreateContext();

        await context.Database.MigrateAsync(cancellationToken);

        Assert.Empty(await context.Database.GetPendingMigrationsAsync(cancellationToken));
        Assert.Equal(
            context.Database.GetMigrations(),
            await context.Database.GetAppliedMigrationsAsync(cancellationToken));
    }

    [Fact]
    public async Task AddingMonitorsPreservesExistingDomains()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = TestDatabase.Create();
        await using var context = database.CreateContext();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("20261123233524_AddServerSettings", cancellationToken);

        var account = new MspAccount("MSP", DateTimeOffset.UtcNow);
        var organization = new Organization(account.Id, "Client");
        var domain = new MonitoredDomain(account.Id, organization.Id, "www.client.ch", 443, "client.ch");
        var settings = new MonitoringSettings(account.Id);
        settings.Change(60, true, false, true);
        var checkedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        context.Add(account);
        await context.SaveChangesAsync(cancellationToken);
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"Organizations\" (\"Id\", \"MspAccountId\", \"Name\") VALUES ({organization.Id}, {account.Id}, {organization.Name})",
            cancellationToken);
        context.AddRange(domain, settings,
            new SslCertificateSnapshot(domain, checkedAt, SslCheckResult.Failure("unreachable"), false),
            new DomainRegistrationSnapshot(domain, checkedAt, DomainRegistrationResult.Failure("unreachable")));
        await context.SaveChangesAsync(cancellationToken);
        await migrator.MigrateAsync(cancellationToken: cancellationToken);

        await using var tenantContext = database.CreateContext(TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin));
        Assert.Equal(domain.Id, (await tenantContext.MonitoredDomains.SingleAsync(cancellationToken)).Id);
        Assert.Empty((await tenantContext.Organizations.SingleAsync(cancellationToken)).NotificationRecipients);
        var monitors = await tenantContext.DomainMonitors.ToDictionaryAsync(m => m.Kind, cancellationToken);
        Assert.Equal(3, monitors.Count);
        Assert.Equal((60, true, checkedAt.AddMinutes(60)), (monitors[CheckKinds.Ssl].IntervalMinutes, monitors[CheckKinds.Ssl].IsEnabled, monitors[CheckKinds.Ssl].NextRunAt));
        Assert.Equal((60, false), (monitors[CheckKinds.Dns].IntervalMinutes, monitors[CheckKinds.Dns].IsEnabled));
        Assert.Equal((1440, true, checkedAt.AddDays(1)), (monitors[CheckKinds.Registration].IntervalMinutes, monitors[CheckKinds.Registration].IsEnabled, monitors[CheckKinds.Registration].NextRunAt));
    }
}
