using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CertSight.Infrastructure.Tests.Persistence;

[Trait("Category", "Integration")]
public sealed class TenantEntitiesTests
{
    [Fact]
    public async Task TenantGraphRoundTrips()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var account = new MspAccount("Contoso IT", DateTimeOffset.UtcNow);
        var organization = new Organization(account.Id, "Client SA");
        var user = new AppUser(account.Id, "client@example.com");
        var membership = new OrganizationMembership(account.Id, user.Id, organization.Id);
        var domain = new MonitoredDomain(account.Id, organization.Id, "www.client.ch", MonitoredDomain.DefaultPort, "client.ch");

        await using (var context = database.CreateContext())
        {
            context.AddRange(account, organization, user, membership, domain);
            await context.SaveChangesAsync(cancellationToken);
        }

        await using (var context = database.CreateContext(TestTenant.For(account.Id, user.Id, Roles.MspAdmin)))
        {
            var saved = await context.MonitoredDomains.SingleAsync(cancellationToken);
            Assert.Equal((account.Id, organization.Id, "www.client.ch", 443, "client.ch", true),
                (saved.MspAccountId, saved.OrganizationId, saved.Hostname, saved.Port, saved.RegistrableDomain, saved.IsEnabled));
            Assert.Equal(user.Id, (await context.OrganizationMemberships.SingleAsync(cancellationToken)).AppUserId);
            Assert.Equal(account.Id, (await context.Users.SingleAsync(cancellationToken)).MspAccountId);
        }
    }

    [Fact]
    public async Task DomainCannotReferenceOrganizationOfAnotherMspAccount()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var context = database.CreateContext();
        var (accountA, accountB) = (new MspAccount("MSP A", DateTimeOffset.UtcNow), new MspAccount("MSP B", DateTimeOffset.UtcNow));
        var organizationOfB = new Organization(accountB.Id, "Client B");
        context.AddRange(accountA, accountB, organizationOfB);
        await context.SaveChangesAsync(cancellationToken);

        context.Add(new MonitoredDomain(accountA.Id, organizationOfB.Id, "www.client.ch", 443, "client.ch"));

        await AssertForeignKeyViolationAsync(() => context.SaveChangesAsync(cancellationToken));
    }

    [Fact]
    public async Task MembershipCannotLinkUserToOrganizationOfAnotherMspAccount()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var context = database.CreateContext();
        var (accountA, accountB) = (new MspAccount("MSP A", DateTimeOffset.UtcNow), new MspAccount("MSP B", DateTimeOffset.UtcNow));
        var userOfA = new AppUser(accountA.Id, "user@a.example");
        var organizationOfB = new Organization(accountB.Id, "Client B");
        context.AddRange(accountA, accountB, userOfA, organizationOfB);
        await context.SaveChangesAsync(cancellationToken);

        context.Add(new OrganizationMembership(accountA.Id, userOfA.Id, organizationOfB.Id));

        await AssertForeignKeyViolationAsync(() => context.SaveChangesAsync(cancellationToken));
    }

    [Fact]
    public async Task HostnameAndPortAreUniquePerOrganization()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var context = database.CreateContext();
        var account = new MspAccount("Contoso IT", DateTimeOffset.UtcNow);
        var organization = new Organization(account.Id, "Client SA");
        context.AddRange(
            account,
            organization,
            new MonitoredDomain(account.Id, organization.Id, "www.client.ch", 443, "client.ch"),
            new MonitoredDomain(account.Id, organization.Id, "www.client.ch", 443, "client.ch"));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellationToken));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }

    [Fact]
    public async Task MonitorRoundTripsAndIsDeletedWithDomain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var account = new MspAccount("MSP", DateTimeOffset.UtcNow);
        var organization = new Organization(account.Id, "Client");
        var domain = new MonitoredDomain(account.Id, organization.Id, "www.client.ch", 443, "client.ch");
        var now = DateTimeOffset.UtcNow;
        var monitor = new DomainMonitor(account.Id, domain.Id, CheckKinds.Dns, 360, now);
        var leaseId = Guid.NewGuid();
        monitor.SetLease(leaseId, now.AddMinutes(5));

        await using (var context = database.CreateContext())
        {
            context.AddRange(account, organization, domain, monitor);
            await context.SaveChangesAsync(cancellationToken);
        }

        await using (var context = database.CreateContext(TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin)))
        {
            var saved = await context.DomainMonitors.SingleAsync(cancellationToken);
            Assert.Equal((domain.Id, CheckKinds.Dns, 360, true, leaseId),
                (saved.MonitoredDomainId, saved.Kind, saved.IntervalMinutes, saved.IsEnabled, saved.LeaseId));
            Assert.Equal(now.ToUnixTimeMilliseconds(), saved.NextRunAt.ToUnixTimeMilliseconds());
            Assert.Equal(now.AddMinutes(5).ToUnixTimeMilliseconds(), saved.LeaseExpiresAt!.Value.ToUnixTimeMilliseconds());
        }

        await using (var context = database.CreateContext(TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin)))
        {
            context.MonitoredDomains.Remove(await context.MonitoredDomains.SingleAsync(cancellationToken));
            await context.SaveChangesAsync(cancellationToken);
            Assert.Empty(await context.DomainMonitors.ToListAsync(cancellationToken));
        }
    }

    [Fact]
    public async Task MonitorCannotReferenceDomainOfAnotherAccount()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var context = database.CreateContext();
        var (accountA, accountB) = (new MspAccount("MSP A", DateTimeOffset.UtcNow), new MspAccount("MSP B", DateTimeOffset.UtcNow));
        var organization = new Organization(accountB.Id, "Client B");
        var domain = new MonitoredDomain(accountB.Id, organization.Id, "www.client.ch", 443, "client.ch");
        context.AddRange(accountA, accountB, organization, domain);
        await context.SaveChangesAsync(cancellationToken);
        context.Add(new DomainMonitor(accountA.Id, domain.Id, CheckKinds.Ssl, 360, DateTimeOffset.UtcNow));

        await AssertForeignKeyViolationAsync(() => context.SaveChangesAsync(cancellationToken));
    }

    [Fact]
    public async Task MonitorKindIsUniquePerDomain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var context = database.CreateContext();
        var account = new MspAccount("MSP", DateTimeOffset.UtcNow);
        var organization = new Organization(account.Id, "Client");
        var domain = new MonitoredDomain(account.Id, organization.Id, "www.client.ch", 443, "client.ch");
        context.AddRange(account, organization, domain,
            new DomainMonitor(account.Id, domain.Id, CheckKinds.Ssl, 360, DateTimeOffset.UtcNow),
            new DomainMonitor(account.Id, domain.Id, CheckKinds.Ssl, 360, DateTimeOffset.UtcNow));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellationToken));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }

    private static async Task AssertForeignKeyViolationAsync(Func<Task> action)
    {
        var exception = await Assert.ThrowsAsync<DbUpdateException>(action);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }
}
