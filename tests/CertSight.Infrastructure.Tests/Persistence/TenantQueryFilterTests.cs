using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Tests.Persistence;

/// <summary>
/// MSP account A: organizations A1 and A2, one domain each, a client user member of A1 and one without membership.
/// MSP account B: organization B1 and its domain.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TenantQueryFilterTests : IAsyncLifetime
{
    private readonly MspAccount _accountA = new("MSP A", DateTimeOffset.UtcNow);
    private readonly MspAccount _accountB = new("MSP B", DateTimeOffset.UtcNow);
    private TestDatabase _database = null!;
    private Organization _a1 = null!;
    private Organization _a2 = null!;
    private Organization _b1 = null!;
    private AppUser _clientOfA1 = null!;
    private AppUser _clientWithoutMembership = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        (_a1, _a2, _b1) = (new(_accountA.Id, "Client A1"), new(_accountA.Id, "Client A2"), new(_accountB.Id, "Client B1"));
        _clientOfA1 = new AppUser(_accountA.Id, "client@a1.example");
        _clientWithoutMembership = new AppUser(_accountA.Id, "client@a.example");

        await using var context = _database.CreateContext();
        context.AddRange(_accountA, _accountB, _a1, _a2, _b1, _clientOfA1, _clientWithoutMembership);
        var domains = new[] { Domain(_a1, "www.a1.example"), Domain(_a2, "www.a2.example"), Domain(_b1, "www.b1.example") };
        context.Add(new OrganizationMembership(_accountA.Id, _clientOfA1.Id, _a1.Id));
        context.AddRange(domains);
        context.AddRange(domains.Select(d => new DomainMonitor(d.MspAccountId, d.Id, CheckKinds.Ssl, 360, DateTimeOffset.UtcNow)));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Theory]
    [InlineData(Roles.MspAdmin)]
    [InlineData(Roles.MspOperator)]
    public async Task MspUserSeesAllDataOfItsAccountOnly(string role)
    {
        await AssertVisibleAsync(
            TestTenant.For(_accountA.Id, Guid.CreateVersion7(), role),
            ["Client A1", "Client A2"], ["www.a1.example", "www.a2.example"], [_clientOfA1.Id]);
        await AssertVisibleAsync(TestTenant.For(_accountB.Id, Guid.CreateVersion7(), role), ["Client B1"], ["www.b1.example"], []);
    }

    [Fact]
    public async Task ClientUserSeesOnlyOrganizationsOfItsMemberships()
    {
        await AssertVisibleAsync(
            TestTenant.For(_accountA.Id, _clientOfA1.Id, Roles.ClientUser), ["Client A1"], ["www.a1.example"], [_clientOfA1.Id]);
    }

    [Fact]
    public async Task ClientUserWithoutMembershipSeesNothing()
    {
        await AssertVisibleAsync(TestTenant.For(_accountA.Id, _clientWithoutMembership.Id, Roles.ClientUser), [], [], []);
    }

    [Fact]
    public async Task NothingIsVisibleWithoutTenant()
    {
        await AssertVisibleAsync(TestTenant.None(), [], [], []);
    }

    [Fact]
    public async Task RemovingMembershipRevokesAccessImmediately()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = _database.CreateContext(TestTenant.For(_accountA.Id, _clientOfA1.Id, Roles.ClientUser));
        Assert.True(await context.Organizations.AnyAsync(cancellationToken));

        context.OrganizationMemberships.Remove(await context.OrganizationMemberships.SingleAsync(cancellationToken));
        await context.SaveChangesAsync(cancellationToken);

        Assert.False(await context.Organizations.AnyAsync(cancellationToken));
        Assert.False(await context.MonitoredDomains.AnyAsync(cancellationToken));
        Assert.False(await context.DomainMonitors.AnyAsync(cancellationToken));
    }

    private static MonitoredDomain Domain(Organization organization, string hostname) =>
        new(organization.MspAccountId, organization.Id, hostname, MonitoredDomain.DefaultPort, hostname[4..]);

    private async Task AssertVisibleAsync(ITenantContext tenant, string[] organizations, string[] domains, Guid[] membershipUsers)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = _database.CreateContext(tenant);

        Assert.Equal(organizations, await context.Organizations.Select(o => o.Name).Order().ToArrayAsync(cancellationToken));
        Assert.Equal(domains, await context.MonitoredDomains.Select(d => d.Hostname).Order().ToArrayAsync(cancellationToken));
        Assert.Equal(domains, await (from monitor in context.DomainMonitors
                                     join domain in context.MonitoredDomains on monitor.MonitoredDomainId equals domain.Id
                                     orderby domain.Hostname
                                     select domain.Hostname).ToArrayAsync(cancellationToken));
        Assert.Equal(domains.Length, await context.DomainMonitors.CountAsync(cancellationToken));
        Assert.Equal(membershipUsers, await context.OrganizationMemberships.Select(m => m.AppUserId).ToArrayAsync(cancellationToken));
    }
}
