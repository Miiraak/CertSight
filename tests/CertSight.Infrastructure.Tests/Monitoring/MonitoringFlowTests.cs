using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Monitoring;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Tests.Monitoring;

[Trait("Category", "Integration")]
public sealed class MonitoringFlowTests : IAsyncLifetime
{
    private readonly MspAccount _accountA = new("MSP A", DateTimeOffset.UtcNow);
    private readonly MspAccount _accountB = new("MSP B", DateTimeOffset.UtcNow);
    private readonly FakeSsl _ssl = new();
    private readonly FakeDns _dns = new();
    private TestDatabase _database = null!;
    private Organization _a1 = null!;
    private Organization _a2 = null!;
    private MonitoredDomain _domainA1 = null!;
    private MonitoredDomain _domainA2 = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        _a1 = new Organization(_accountA.Id, "Client A1");
        _a2 = new Organization(_accountA.Id, "Client A2");
        var b1 = new Organization(_accountB.Id, "Client B1");
        _domainA1 = new MonitoredDomain(_accountA.Id, _a1.Id, "www.a1.example", 443, "a1.example");
        _domainA2 = new MonitoredDomain(_accountA.Id, _a2.Id, "www.a2.example", 443, "a2.example");

        await using var context = _database.CreateContext();
        context.AddRange(
            _accountA, _accountB, _a1, _a2, b1, _domainA1, _domainA2,
            new MonitoredDomain(_accountB.Id, b1.Id, "www.b1.example", 443, "b1.example"));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task RecordsSnapshotsAndDetectsCertificateAndDnsChanges()
    {
        var now = DateTimeOffset.UtcNow;
        await RunAsync(_domainA1, now);
        _ssl.Result = Certificate("NEW", now.AddDays(5));
        _dns.Records = [new("A", "192.0.2.2"), new("NS", "ns1.a1.example")];
        await RunAsync(_domainA1, now.AddHours(1));

        await using var context = _database.CreateContext(Tenant(_accountA));
        var ssl = await context.SslCertificateSnapshots.OrderBy(s => s.CheckedAt).ToListAsync(TestContext.Current.CancellationToken);
        var dns = await context.DnsRecordSnapshots.OrderBy(s => s.CheckedAt).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal([false, true], ssl.Select(s => s.CertificateChanged));
        Assert.Empty(dns[0].Changes);
        Assert.Equal(["+ A 192.0.2.2", "+ NS ns1.a1.example", "- A 192.0.2.1"], dns[1].Changes);
    }

    [Fact]
    public async Task DashboardShowsOnlyAccessibleDomains()
    {
        var now = DateTimeOffset.UtcNow;
        _ssl.Result = Certificate("OLD", now.AddDays(10));
        await RunAsync(_domainA1, now);
        await RunAsync(_domainA2, now);

        var msp = await DashboardAsync(Tenant(_accountA));
        Assert.Equal(2, msp.DomainCount);
        Assert.Equal(2, msp.StatusCounts[SslStatus.Warning]);
        Assert.Equal(2, msp.NeedingAttention.Count);

        var other = await DashboardAsync(Tenant(_accountB));
        Assert.Equal(1, other.DomainCount);
        Assert.Equal(1, other.StatusCounts[SslStatus.NotChecked]);
        Assert.Empty(other.LatestChecks);

        var client = await DashboardAsync(TestTenant.For(_accountA.Id, Guid.CreateVersion7(), Roles.ClientUser));
        Assert.Equal(0, client.DomainCount);
    }

    private static CertSight.Infrastructure.Tenancy.TenantContext Tenant(MspAccount account) =>
        TestTenant.For(account.Id, Guid.CreateVersion7(), Roles.MspAdmin);

    private async Task<Dashboard> DashboardAsync(CertSight.Infrastructure.Tenancy.TenantContext tenant)
    {
        await using var context = _database.CreateContext(tenant);
        var domains = new DomainService(context, tenant, new PublicSuffixList());
        return await new MonitoringQueryService(context, domains, TimeProvider.System)
            .GetDashboardAsync(TestContext.Current.CancellationToken);
    }

    private async Task RunAsync(MonitoredDomain domain, DateTimeOffset at)
    {
        // Same tenant as the Worker uses: the MSP account of the domain.
        var tenant = TestTenant.None();
        tenant.SetSystem(domain.MspAccountId);
        await using var context = _database.CreateContext(tenant);
        var runner = new DomainCheckRunner(context, _ssl, _dns, new FixedTime(at));
        Assert.True(await runner.RunAsync(domain.Id, TestContext.Current.CancellationToken));
    }

    private static SslCheckResult Certificate(string thumbprint, DateTimeOffset notAfter) =>
        new(true, null, "CN=www", "CN=Issuer", notAfter.AddDays(-80), notAfter, thumbprint, ["www.a1.example"], true, null, true);

    private sealed class FakeSsl : ISslCertificateChecker
    {
        public SslCheckResult Result { get; set; } = Certificate("OLD", DateTimeOffset.UtcNow.AddDays(60));

        public Task<SslCheckResult> CheckAsync(string hostname, int port, CancellationToken cancellationToken) => Task.FromResult(Result);
    }

    private sealed class FakeDns : IDnsChecker
    {
        public IReadOnlyList<DnsRecord> Records { get; set; } = [new("A", "192.0.2.1")];

        public Task<DnsCheckResult> CheckAsync(string hostname, CancellationToken cancellationToken) =>
            Task.FromResult(new DnsCheckResult(true, null, Records));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
