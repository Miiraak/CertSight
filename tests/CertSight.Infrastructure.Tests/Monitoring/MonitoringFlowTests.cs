using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests.Monitoring;

[Trait("Category", "Integration")]
public sealed class MonitoringFlowTests : IAsyncLifetime
{
    private readonly MspAccount _accountA = new("MSP A", DateTimeOffset.UtcNow);
    private readonly MspAccount _accountB = new("MSP B", DateTimeOffset.UtcNow);
    private readonly FakeSsl _ssl = new();
    private readonly FakeDns _dns = new();
    private readonly FakeRegistration _registration = new();
    private readonly FakeHttp _http = new();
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
    public async Task AccountAnalysesMinusDomainExclusionsReachTheCheckerAndIssuerChangesAreRecorded()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using (var context = _database.CreateContext(Tenant(_accountA)))
        {
            var settings = new MonitoringSettings(_accountA.Id);
            settings.Change(MonitoringSettings.DefaultIntervalMinutes, true, true, true, AnalysisOptions.All);
            context.MonitoringSettings.Add(settings);
            await context.SaveChangesAsync(cancellationToken);
        }

        var tenantA = Tenant(_accountA);
        await using (var context = _database.CreateContext(tenantA))
        {
            var domains = new DomainService(context, tenantA, new PublicSuffixList(), TimeProvider.System, NullLogger<DomainService>.Instance);
            Assert.True(await domains.UpdateAnalysesAsync(
                _domainA1.Id, new(TlsMode.SmtpStartTls, AnalysisOptions.SslLegacyProtocols, ["sel1"]), cancellationToken));
        }

        var tenantB = Tenant(_accountB);
        await using (var context = _database.CreateContext(tenantB))
        {
            var domains = new DomainService(context, tenantB, new PublicSuffixList(), TimeProvider.System, NullLogger<DomainService>.Instance);
            Assert.False(await domains.UpdateAnalysesAsync(_domainA2.Id, new(TlsMode.SmtpStartTls, AnalysisOptions.All), cancellationToken));
            Assert.Null(await domains.GetAnalysesAsync(_domainA2.Id, cancellationToken));
        }

        var now = DateTimeOffset.UtcNow;
        await RunAsync(_domainA1, now, CheckKinds.Ssl | CheckKinds.Dns);
        Assert.Equal(new SslCheckOptions(TlsMode.SmtpStartTls, AnalysisOptions.SslAllAddresses), _ssl.LastOptions);
        Assert.Equal(AnalysisOptions.DnsAuthoritative, _dns.LastOptions!.Analyses);
        Assert.Equal(["sel1"], _dns.LastOptions.DkimSelectors!);
        await RunAsync(_domainA2, now, CheckKinds.Ssl);
        Assert.Equal(new SslCheckOptions(TlsMode.Direct, AnalysisOptions.Ssl), _ssl.LastOptions);

        _ssl.Result = Certificate("RENEWED", now.AddDays(80)) with { Issuer = "CN=Sectigo RSA DV, O=Sectigo Limited, C=GB" };
        await RunAsync(_domainA1, now.AddHours(1), CheckKinds.Ssl);

        await using var read = _database.CreateContext(tenantA);
        var latest = await read.SslCertificateSnapshots.Where(s => s.MonitoredDomainId == _domainA1.Id)
            .OrderByDescending(s => s.CheckedAt).FirstAsync(cancellationToken);
        Assert.True(latest.CertificateChanged);
        Assert.True(latest.IssuerChanged);
        Assert.Contains(await read.Alerts.Where(a => a.MonitoredDomainId == _domainA1.Id).Select(a => a.Type).ToListAsync(cancellationToken),
            type => type == AlertType.SslIssuerChanged);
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
        Assert.Equal(2, msp.GradeCounts.Values.Sum());
        Assert.Equal(DomainGrader.Letters, msp.GradeCounts.Keys);

        var other = await DashboardAsync(Tenant(_accountB));
        Assert.Equal(1, other.DomainCount);
        Assert.Equal(1, other.StatusCounts[SslStatus.NotChecked]);
        Assert.Empty(other.LatestChecks);
        Assert.Equal(0, other.GradeCounts.Values.Sum());

        var client = await DashboardAsync(TestTenant.For(_accountA.Id, Guid.CreateVersion7(), Roles.ClientUser));
        Assert.Equal(0, client.DomainCount);
    }

    [Fact]
    public async Task RegistrationIsSharedWithinTheAccountAndRegistrarAndNameServerChangesRaiseAlerts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sibling = new MonitoredDomain(_accountA.Id, _a1.Id, "mail.a1.example", 443, "a1.example");
        var b1 = new Organization(_accountB.Id, "Client B2");
        var otherAccount = new MonitoredDomain(_accountB.Id, b1.Id, "shop.a1.example", 443, "a1.example");
        await using (var context = _database.CreateContext())
        {
            var settings = new MonitoringSettings(_accountA.Id);
            settings.Change(MonitoringSettings.DefaultIntervalMinutes, true, true, true, AnalysisOptions.All);
            context.AddRange(sibling, b1, otherAccount, settings);
            await context.SaveChangesAsync(cancellationToken);
        }

        var now = DateTimeOffset.UtcNow;
        await RunAsync(_domainA1, now, CheckKinds.Registration);
        Assert.Equal(AnalysisOptions.RegistrationWhois, _registration.LastOptions);
        await RunAsync(sibling, now.AddMinutes(10), CheckKinds.Registration);
        Assert.Equal(1, _registration.Calls);

        // Another MSP account never reuses the data of account A.
        await RunAsync(otherAccount, now.AddMinutes(10), CheckKinds.Registration);
        Assert.Equal(2, _registration.Calls);
        Assert.Equal(AnalysisOptions.None, _registration.LastOptions);

        // A WHOIS fallback in between does not hide the change from the next RDAP result.
        var rdap = _registration.Result;
        _registration.Result = rdap with { Registrar = "WHOIS form of the registrar", Source = RegistrationSource.Whois };
        await RunAsync(_domainA1, now + DomainCheckRunner.SharedRegistrationLifetime + TimeSpan.FromMinutes(30), CheckKinds.Registration);
        _registration.Result = rdap with { Registrar = "Other Registrar SA", NameServers = ["ns1.other.example"] };
        await RunAsync(_domainA1, now + (DomainCheckRunner.SharedRegistrationLifetime * 2) + TimeSpan.FromMinutes(30), CheckKinds.Registration);
        Assert.Equal(4, _registration.Calls);

        await using var tenantContext = _database.CreateContext(Tenant(_accountA));
        var shared = await tenantContext.DomainRegistrationSnapshots.SingleAsync(s => s.MonitoredDomainId == sibling.Id, cancellationToken);
        Assert.Equal(["ns1.dns.example", "ns2.dns.example"], shared.NameServers);
        var latest = await tenantContext.DomainRegistrationSnapshots
            .Where(s => s.MonitoredDomainId == _domainA1.Id).OrderByDescending(s => s.CheckedAt).FirstAsync(cancellationToken);
        Assert.True(latest.RegistrarChanged);
        Assert.True(latest.NameServersChanged);
        var alerts = await tenantContext.Alerts.Where(a => a.MonitoredDomainId == _domainA1.Id).Select(a => a.Type).ToListAsync(cancellationToken);
        Assert.Contains(AlertType.DomainRegistrarChanged, alerts);
        Assert.Contains(AlertType.DomainNameServersChanged, alerts);
    }

    [Fact]
    public async Task WebsiteCheckUsesTheDomainPathAndKeywordAndSkipsMailServersAndExcludedDomains()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenantA = Tenant(_accountA);
        await using (var context = _database.CreateContext(tenantA))
        {
            var domains = new DomainService(context, tenantA, new PublicSuffixList(), TimeProvider.System, NullLogger<DomainService>.Instance);
            Assert.True(await domains.UpdateAnalysesAsync(
                _domainA1.Id, new(TlsMode.Direct, AnalysisOptions.None, HttpPath: "/health", ExpectedKeyword: "OK"), cancellationToken));
            Assert.True(await domains.UpdateAnalysesAsync(_domainA2.Id, new(TlsMode.SmtpStartTls, AnalysisOptions.None), cancellationToken));
        }

        var now = DateTimeOffset.UtcNow;
        await RunAsync(_domainA1, now, CheckKinds.Http);
        Assert.Equal(new HttpCheckOptions("/health", "OK"), _http.LastOptions);
        await RunAsync(_domainA2, now, CheckKinds.Http);
        Assert.Equal(1, _http.Calls);

        await using (var context = _database.CreateContext(tenantA))
        {
            var domains = new DomainService(context, tenantA, new PublicSuffixList(), TimeProvider.System, NullLogger<DomainService>.Instance);
            Assert.True(await domains.UpdateAnalysesAsync(_domainA1.Id, new(TlsMode.Direct, AnalysisOptions.None, HttpExcluded: true), cancellationToken));
        }

        await RunAsync(_domainA1, now.AddHours(1), CheckKinds.Http);
        Assert.Equal(1, _http.Calls);

        await using var verify = _database.CreateContext(tenantA);
        var snapshot = Assert.Single(await verify.HttpCheckSnapshots.ToListAsync(cancellationToken));
        Assert.Equal((_domainA1.Id, 200, 120), (snapshot.MonitoredDomainId, snapshot.StatusCode, snapshot.ResponseTimeMs));
        await using var otherTenant = _database.CreateContext(Tenant(_accountB));
        Assert.Empty(await otherTenant.HttpCheckSnapshots.ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task ChecksOnlyRequestedKindsAndClearsRequestAndReportsExpiringDomainNames()
    {
        var now = DateTimeOffset.UtcNow;
        await RunAsync(_domainA1, now, CheckKinds.Registration);
        await using (var context = _database.CreateContext(Tenant(_accountA)))
        {
            Assert.Empty(await context.SslCertificateSnapshots.ToListAsync(TestContext.Current.CancellationToken));
            Assert.Single(await context.DomainRegistrationSnapshots.ToListAsync(TestContext.Current.CancellationToken));
        }

        var tenant = Tenant(_accountA);
        await using (var requestContext = _database.CreateContext())
        {
            var domains = await requestContext.MonitoredDomains.IgnoreQueryFilters()
                .Where(d => d.MspAccountId == _accountA.Id).ToListAsync(TestContext.Current.CancellationToken);
            domains.ForEach(d => d.RequestCheck(now));
            await requestContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(2, (await DashboardAsync(tenant)).PendingChecks);

        await RunAsync(_domainA1, now.AddMinutes(1), CheckKinds.Ssl);

        var dashboard = await DashboardAsync(tenant);
        Assert.Equal(1, dashboard.PendingChecks);
        var expiring = Assert.Single(dashboard.RegistrationsExpiring);
        Assert.Equal(ExpirationSeverity.Notice, expiring.Severity);
    }

    [Fact]
    public async Task SettingsAreSavedPerAccountAndHiddenFromClientUsers()
    {
        var tenantA = Tenant(_accountA);
        await using (var context = _database.CreateContext(tenantA))
        {
            var service = new MonitoringSettingsService(context, tenantA, TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance);
            Assert.Equal(MonitoringSettings.DefaultIntervalMinutes, (await service.GetAsync(TestContext.Current.CancellationToken)).CheckIntervalMinutes);
            await service.SaveAsync(new(30, true, false, true, Thresholds: new(60, 21, 5, 4)), TestContext.Current.CancellationToken);
        }

        var tenantB = Tenant(_accountB);
        await using var contextB = _database.CreateContext(tenantB);
        var other = await new MonitoringSettingsService(contextB, tenantB, TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance).GetAsync(TestContext.Current.CancellationToken);
        await using var contextA = _database.CreateContext(Tenant(_accountA));
        var saved = await new MonitoringSettingsService(contextA, Tenant(_accountA), TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance).GetAsync(TestContext.Current.CancellationToken);
        var client = TestTenant.For(_accountA.Id, Guid.CreateVersion7(), Roles.ClientUser);
        await using var clientContext = _database.CreateContext(client);

        Assert.Equal(MonitoringSettings.DefaultIntervalMinutes, other.CheckIntervalMinutes);
        Assert.Equal(new MonitoringSettingsValues(30, true, false, true, Thresholds: new(60, 21, 5, 4)), saved);
        Assert.Equal(AlertThresholds.Default, other.Thresholds);
        Assert.Empty(await clientContext.MonitoringSettings.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CheckAllChecksActiveDomainsOfTheTenantAtOnceAndHonoursSettings()
    {
        var tenant = Tenant(_accountA);
        await using var context = _database.CreateContext(tenant);
        var settings = new MonitoringSettingsService(context, tenant, TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance);
        using var provider = CheckServices();
        var service = new ManualCheckService(
            context, tenant, settings, provider.GetRequiredService<IServiceScopeFactory>(), Options.Create(new MonitoringOptions()), TimeProvider.System);

        Assert.Equal(new BulkCheckResult(2, 0), await service.CheckAllAsync(TestContext.Current.CancellationToken));
        await settings.SaveAsync(new(60, true, false, false), TestContext.Current.CancellationToken);
        Assert.Equal(new BulkCheckResult(2, 0), await service.CheckAllAsync(TestContext.Current.CancellationToken));

        await using var all = _database.CreateContext();
        Assert.Equal(4, await all.SslCertificateSnapshots.IgnoreQueryFilters().CountAsync(s => s.MspAccountId == _accountA.Id, TestContext.Current.CancellationToken));
        Assert.Equal(2, await all.DnsRecordSnapshots.IgnoreQueryFilters().CountAsync(s => s.MspAccountId == _accountA.Id, TestContext.Current.CancellationToken));
        Assert.Equal(2, await all.DomainRegistrationSnapshots.IgnoreQueryFilters().CountAsync(s => s.MspAccountId == _accountA.Id, TestContext.Current.CancellationToken));
        Assert.Equal(0, await all.SslCertificateSnapshots.IgnoreQueryFilters().CountAsync(s => s.MspAccountId == _accountB.Id, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WorkerHeartbeatTellsWhetherTheWorkerIsRunning()
    {
        using var provider = CheckServices();
        var service = new WorkerHeartbeatService(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
        var cancellationToken = TestContext.Current.CancellationToken;
        var never = await service.GetStatusAsync(cancellationToken);
        Assert.False(never.Running);
        Assert.True(never.NeverStarted);

        await service.StartAsync("host", "1.0", TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), cancellationToken);
        await service.BeatAsync(busy: true, cancellationToken);
        var busy = await service.GetStatusAsync(cancellationToken);
        Assert.True(busy.Running);
        Assert.True(busy.Busy);

        await service.RecordCycleAsync(3, TimeSpan.FromSeconds(2), "boom", cancellationToken);
        var failed = await service.GetStatusAsync(cancellationToken);
        Assert.Equal("boom", failed.LastError);
        Assert.False(failed.Busy);

        await service.RecordCycleAsync(1, TimeSpan.FromSeconds(1), null, cancellationToken);
        Assert.Null((await service.GetStatusAsync(cancellationToken)).LastError);

        await using var context = _database.CreateContext();
        Assert.Single(await context.WorkerHeartbeats.ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task WorkerOrdersReachTheWorkerAndAreNotReplayedAfterARestart()
    {
        using var provider = CheckServices();
        var cancellationToken = TestContext.Current.CancellationToken;
        var heartbeat = new WorkerHeartbeatService(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
        await heartbeat.StartAsync("host", "1.0", TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), cancellationToken);

        await using var context = _database.CreateContext();
        var control = new WorkerControlService(context, TimeProvider.System, NullLogger<WorkerControlService>.Instance);
        await control.PauseAsync(null, cancellationToken);
        await control.RequestCycleAsync(null, cancellationToken);
        await control.RequestRestartAsync(null, cancellationToken);

        var orders = await heartbeat.BeatAsync(busy: false, cancellationToken);
        Assert.True(orders.Paused);
        Assert.NotNull(orders.CycleRequestedAt);
        Assert.NotNull(orders.RestartRequestedAt);
        Assert.True((await heartbeat.GetStatusAsync(cancellationToken)).RestartPending);

        // The restarted Worker starts again: the restart order no longer shows as pending.
        await Task.Delay(20, cancellationToken);
        await heartbeat.StartAsync("host", "1.0", TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), cancellationToken);
        var status = await heartbeat.GetStatusAsync(cancellationToken);
        Assert.False(status.RestartPending);
        Assert.True(status.Paused);

        await control.ResumeAsync(null, cancellationToken);
        Assert.False((await heartbeat.GetStatusAsync(cancellationToken)).Paused);
    }

    private ServiceProvider CheckServices() => new ServiceCollection()
        .AddOptions()
        .AddLogging()
        .AddSingleton<ISslCertificateChecker>(_ssl)
        .AddSingleton<IDnsChecker>(_dns)
        .AddSingleton<IDomainRegistrationChecker>(_registration)
        .AddSingleton<IHttpChecker>(_http)
        .AddSingleton(TimeProvider.System)
        .AddScoped<CertSight.Infrastructure.Tenancy.TenantContext>()
        .AddScoped<ITenantContext>(p => p.GetRequiredService<CertSight.Infrastructure.Tenancy.TenantContext>())
        .AddDbContext<CertSight.Infrastructure.Persistence.CertSightDbContext>(o => o.UseNpgsql(_database.ConnectionString))
        .AddScoped<AlertService>()
        .AddSingleton<DomainCheckLimiter>()
        .AddScoped<DomainCheckRunner>()
        .BuildServiceProvider();

    private static CertSight.Infrastructure.Tenancy.TenantContext Tenant(MspAccount account) =>
        TestTenant.For(account.Id, Guid.CreateVersion7(), Roles.MspAdmin);

    private async Task<Dashboard> DashboardAsync(CertSight.Infrastructure.Tenancy.TenantContext tenant)
    {
        await using var context = _database.CreateContext(tenant);
        var domains = new DomainService(context, tenant, new PublicSuffixList(), TimeProvider.System, NullLogger<DomainService>.Instance);
        return await new MonitoringQueryService(context, domains, new AlertService(context, TimeProvider.System, NullLogger<AlertService>.Instance), TimeProvider.System)
            .GetDashboardAsync(TestContext.Current.CancellationToken);
    }

    private async Task RunAsync(MonitoredDomain domain, DateTimeOffset at, CheckKinds kinds = CheckKinds.All)
    {
        // Same tenant as the Worker uses: the MSP account of the domain.
        var tenant = TestTenant.None();
        tenant.SetSystem(domain.MspAccountId);
        await using var context = _database.CreateContext(tenant);
        using var limiter = new DomainCheckLimiter(Options.Create(new MonitoringOptions()));
        var runner = new DomainCheckRunner(context, _ssl, _dns, _registration, _http, new AlertService(context, new FixedTime(at), NullLogger<AlertService>.Instance), limiter, new FixedTime(at), NullLogger<DomainCheckRunner>.Instance);
        Assert.True(await runner.RunAsync(domain.Id, kinds, TestContext.Current.CancellationToken));
    }

    private static SslCheckResult Certificate(string thumbprint, DateTimeOffset notAfter) =>
        new(true, null, "CN=www", "CN=Issuer", notAfter.AddDays(-80), notAfter, thumbprint, ["www.a1.example"], true, null, true);

    private sealed class FakeSsl : ISslCertificateChecker
    {
        public SslCheckResult Result { get; set; } = Certificate("OLD", DateTimeOffset.UtcNow.AddDays(60));

        public SslCheckOptions? LastOptions { get; private set; }

        public Task<SslCheckResult> CheckAsync(string hostname, int port, SslCheckOptions checkOptions, CancellationToken cancellationToken)
        {
            LastOptions = checkOptions;
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeDns : IDnsChecker
    {
        public IReadOnlyList<DnsRecord> Records { get; set; } = [new("A", "192.0.2.1")];

        public DnsCheckOptions? LastOptions { get; private set; }

        public Task<DnsCheckResult> CheckAsync(string hostname, string registrableDomain, DnsCheckOptions checkOptions, CancellationToken cancellationToken)
        {
            LastOptions = checkOptions;
            return Task.FromResult(new DnsCheckResult(true, null, Records));
        }
    }

    private sealed class FakeRegistration : IDomainRegistrationChecker
    {
        public DomainRegistrationResult Result { get; set; } =
            new(true, null, "Registrar SA", null, DateTimeOffset.UtcNow.AddDays(20), ["active"], ["ns1.dns.example", "ns2.dns.example"]);

        public int Calls { get; private set; }

        public AnalysisOptions? LastOptions { get; private set; }

        public Task<DomainRegistrationResult> CheckAsync(string registrableDomain, AnalysisOptions checkOptions, CancellationToken cancellationToken)
        {
            Calls++;
            LastOptions = checkOptions;
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeHttp : IHttpChecker
    {
        public HttpCheckOptions? LastOptions { get; private set; }

        public int Calls { get; private set; }

        public Task<HttpCheckResult> CheckAsync(string hostname, int port, HttpCheckOptions checkOptions, CancellationToken cancellationToken)
        {
            Calls++;
            LastOptions = checkOptions;
            return Task.FromResult(new HttpCheckResult(true, null) { StatusCode = 200, ResponseTimeMs = 120 });
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
