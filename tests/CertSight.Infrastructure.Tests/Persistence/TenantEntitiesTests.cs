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

    private static async Task AssertForeignKeyViolationAsync(Func<Task> action)
    {
        var exception = await Assert.ThrowsAsync<DbUpdateException>(action);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }
}
