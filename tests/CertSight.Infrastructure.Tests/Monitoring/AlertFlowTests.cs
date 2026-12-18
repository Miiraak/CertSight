using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests.Monitoring;

[Trait("Category", "Integration")]
public sealed class AlertFlowTests : IAsyncLifetime
{
    private static readonly DateTimeOffset _start = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly MspAccount _accountA = new("MSP A", _start);
    private readonly MspAccount _accountB = new("MSP B", _start);
    private readonly FakeChecks _checks = new();
    private TestDatabase _database = null!;
    private MonitoredDomain _domain = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        var organization = new Organization(_accountA.Id, "Client A");
        _domain = new MonitoredDomain(_accountA.Id, organization.Id, "www.a.example", 443, "a.example");

        await using var context = _database.CreateContext();
        context.AddRange(_accountA, _accountB, organization, _domain);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task ExpiringCertificateRaisesOneAlertThatEscalatesAndResolvesOnRenewal()
    {
        _checks.Ssl = Certificate(_start.AddDays(10));
        await RunAsync(_start);
        await RunAsync(_start.AddHours(6));

        var alerts = await AlertsAsync();
        var alert = Assert.Single(alerts);
        Assert.Equal((AlertType.SslExpiration, AlertSeverity.Warning, AlertState.Open), (alert.Type, alert.Severity, alert.State));
        Assert.Equal(_start.AddHours(6), alert.LastSeenAt);

        await AcknowledgeAsync(alert.Id, _start.AddHours(7));
        await RunAsync(_start.AddDays(4));
        alert = Assert.Single(await AlertsAsync());
        Assert.Equal((AlertSeverity.Critical, AlertState.Open), (alert.Severity, alert.State));

        _checks.Ssl = Certificate(_start.AddDays(90));
        await RunAsync(_start.AddDays(5));
        alert = Assert.Single(await AlertsAsync());
        Assert.Equal(AlertState.Resolved, alert.State);
        Assert.Equal(_start.AddDays(5), alert.ResolvedAt);

        _checks.Ssl = Certificate(_start.AddDays(5));
        await RunAsync(_start.AddDays(6));
        Assert.Equal([AlertState.Resolved, AlertState.Open], (await AlertsAsync()).OrderBy(a => a.FirstSeenAt).Select(a => a.State));
    }

    [Fact]
    public async Task WebsiteAlertsForRepeatedUnavailabilitySlowResponsesAndRemovedHeaders()
    {
        await using (var context = _database.CreateContext())
        {
            var settings = new MonitoringSettings(_accountA.Id);
            settings.Change(MonitoringSettings.DefaultIntervalMinutes, true, true, true, httpEnabled: true);
            context.MonitoringSettings.Add(settings);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        for (var i = 0; i < 3; i++)
        {
            await RunAsync(_start.AddHours(i), CheckKinds.Http);
        }

        Assert.Empty(await AlertsAsync());

        _checks.Http = Site(4000, new("max-age=31536000", null, "nosniff", "no-referrer", "DENY"));
        await RunAsync(_start.AddHours(3), CheckKinds.Http);
        Assert.Equal(
            [AlertType.HttpSlowResponse, AlertType.HttpSecurityHeaderRemoved],
            (await AlertsAsync()).Where(a => a.State == AlertState.Open).Select(a => a.Type).Order());

        _checks.Http = HttpCheckResult.Failure("Réponse HTTP 503.");
        for (var i = 4; i < 7; i++)
        {
            await RunAsync(_start.AddHours(i), CheckKinds.Http);
        }

        var unavailable = Assert.Single(await AlertsAsync(), a => a.State == AlertState.Open);
        Assert.Equal((AlertType.HttpUnavailable, AlertSeverity.Critical), (unavailable.Type, unavailable.Severity));
        Assert.Contains("503", unavailable.Message, StringComparison.Ordinal);

        // Excluding the domain closes its website alerts on the next check of any kind.
        var tenant = TestTenant.None();
        tenant.SetSystem(_accountA.Id);
        await using (var context = _database.CreateContext(tenant))
        {
            var domain = await context.MonitoredDomains.SingleAsync(TestContext.Current.CancellationToken);
            domain.ChangeHttp("/", null, excluded: true);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await RunAsync(_start.AddHours(7), CheckKinds.Ssl);
        Assert.DoesNotContain(await AlertsAsync(), a => a.State == AlertState.Open);
    }

    [Fact]
    public async Task FailuresRaiseAnAlertOnlyWhenRepeatedAndResolveOnSuccess()
    {
        _checks.Ssl = SslCheckResult.Failure("connexion refusée");
        await RunAsync(_start, CheckKinds.Ssl);
        await RunAsync(_start.AddHours(1), CheckKinds.Ssl);
        Assert.Empty(await AlertsAsync());

        await RunAsync(_start.AddHours(2), CheckKinds.Ssl);
        var alert = Assert.Single(await AlertsAsync());
        Assert.Equal(AlertType.RepeatedFailures, alert.Type);
        Assert.Contains("connexion refusée", alert.Message, StringComparison.Ordinal);

        _checks.Ssl = Certificate(_start.AddDays(90));
        await RunAsync(_start.AddHours(3), CheckKinds.Ssl);
        Assert.Equal(AlertState.Resolved, Assert.Single(await AlertsAsync()).State);
    }

    [Fact]
    public async Task AccountThresholdsAndDomainFailureOverrideDriveAlerts()
    {
        await using (var context = _database.CreateContext())
        {
            var settings = new MonitoringSettings(_accountA.Id);
            settings.ChangeThresholds(new AlertThresholds(NoticeDays: 120, WarningDays: 90, CriticalDays: 30, FailureThreshold: 5));
            context.MonitoringSettings.Add(settings);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await RunAsync(_start, CheckKinds.Ssl);
        var expiration = Assert.Single(await AlertsAsync());
        Assert.Equal((AlertType.SslExpiration, AlertSeverity.Warning), (expiration.Type, expiration.Severity));

        _checks.Ssl = SslCheckResult.Failure("connexion refusée");
        await RunAsync(_start.AddHours(1), CheckKinds.Ssl);
        await RunAsync(_start.AddHours(2), CheckKinds.Ssl);
        Assert.DoesNotContain(await AlertsAsync(), a => a.Type == AlertType.RepeatedFailures);

        var tenant = TestTenant.None();
        tenant.SetSystem(_accountA.Id);
        await using (var context = _database.CreateContext(tenant))
        {
            var domain = await context.MonitoredDomains.SingleAsync(TestContext.Current.CancellationToken);
            domain.ChangeFailureThreshold(1);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await RunAsync(_start.AddHours(3), CheckKinds.Ssl);
        Assert.Contains(await AlertsAsync(), a => a.Type == AlertType.RepeatedFailures && a.State == AlertState.Open);
    }

    [Fact]
    public async Task NotificationsAreQueuedOnlyForOpeningAndEscalation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = TestTenant.For(_accountA.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using (var context = _database.CreateContext(tenant))
        {
            var organization = await context.Organizations.SingleAsync(cancellationToken);
            Assert.True(organization.TrySetNotificationRecipients(["alerts@example.com"]));
            context.SmtpSettings.Add(Smtp(_accountA.Id));
            await context.SaveChangesAsync(cancellationToken);
        }

        _checks.Ssl = Certificate(_start.AddDays(10));
        await RunAsync(_start, CheckKinds.Ssl);
        await RunAsync(_start.AddHours(1), CheckKinds.Ssl);
        await RunAsync(_start.AddDays(4), CheckKinds.Ssl);
        _checks.Ssl = Certificate(_start.AddDays(90));
        await RunAsync(_start.AddDays(5), CheckKinds.Ssl);

        await using (var context = _database.CreateContext(tenant))
        {
            var notifications = await context.NotificationMessages.OrderBy(m => m.CreatedAt).ToListAsync(cancellationToken);
            Assert.Equal(2, notifications.Count);
            Assert.All(notifications, m => Assert.Equal("alerts@example.com", m.Recipient));
            Assert.Contains("nouvelle alerte", notifications[0].Subject, StringComparison.Ordinal);
            Assert.Contains("escalade", notifications[1].Subject, StringComparison.Ordinal);
            Assert.Contains("critique", notifications[1].Subject, StringComparison.Ordinal);
        }

        await using var other = _database.CreateContext(TestTenant.For(_accountB.Id, Guid.NewGuid(), Roles.MspAdmin));
        Assert.Empty(await other.NotificationMessages.ToListAsync(cancellationToken));
        await using var client = _database.CreateContext(TestTenant.For(_accountA.Id, Guid.NewGuid(), Roles.ClientUser));
        Assert.Empty(await client.NotificationMessages.ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task AlertsQueueNoEmailWithoutSmtpServer()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = TestTenant.For(_accountA.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using (var context = _database.CreateContext(tenant))
        {
            Assert.True((await context.Organizations.SingleAsync(cancellationToken)).TrySetNotificationRecipients(["alerts@example.com"]));
            await context.SaveChangesAsync(cancellationToken);
        }

        _checks.Ssl = Certificate(_start.AddDays(10));
        await RunAsync(_start, CheckKinds.Ssl);

        await using var check = _database.CreateContext(tenant);
        Assert.Single(await check.Alerts.ToListAsync(cancellationToken));
        Assert.Empty(await check.NotificationMessages.ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task DisabledNotificationsDoNotQueueAlertsAndSettingsRemainTenantIsolated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = TestTenant.For(_accountA.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using (var context = _database.CreateContext(tenant))
        {
            Assert.True((await context.Organizations.SingleAsync(cancellationToken)).TrySetNotificationRecipients(["alerts@example.com"]));
            context.SmtpSettings.Add(Smtp(_accountA.Id));
            var service = new MonitoringSettingsService(context, tenant, TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance);
            await service.SaveFeaturesAsync(new(false, null), cancellationToken);
        }

        var otherTenant = TestTenant.For(_accountB.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using (var otherContext = _database.CreateContext(otherTenant))
        {
            var otherService = new MonitoringSettingsService(otherContext, otherTenant, TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance);
            Assert.Equal(new MonitoringFeatureValues(true, null), await otherService.GetFeaturesAsync(cancellationToken));
            await otherService.SaveFeaturesAsync(new(true, TimeSpan.FromDays(30)), cancellationToken);
        }

        _checks.Ssl = Certificate(_start.AddDays(10));
        await RunAsync(_start, CheckKinds.Ssl);
        await using (var context = _database.CreateContext(tenant))
        {
            Assert.Single(await context.Alerts.ToListAsync(cancellationToken));
            Assert.Empty(await context.NotificationMessages.ToListAsync(cancellationToken));
            var service = new MonitoringSettingsService(context, tenant, TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance);
            Assert.Equal(new MonitoringFeatureValues(false, null), await service.GetFeaturesAsync(cancellationToken));
            await service.SaveFeaturesAsync(new(true, null), cancellationToken);
        }

        await RunAsync(_start.AddDays(4), CheckKinds.Ssl);
        await using var check = _database.CreateContext(tenant);
        Assert.Single(await check.NotificationMessages.ToListAsync(cancellationToken));
        await using var other = _database.CreateContext(otherTenant);
        var otherSettings = new MonitoringSettingsService(other, otherTenant, TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance);
        Assert.Equal(new MonitoringFeatureValues(true, TimeSpan.FromDays(30)), await otherSettings.GetFeaturesAsync(cancellationToken));
        await using var client = _database.CreateContext(TestTenant.For(_accountA.Id, Guid.NewGuid(), Roles.ClientUser));
        Assert.Empty(await client.MonitoringSettings.ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task AlertsAreIsolatedBetweenTenantsAndClientsWithoutMembership()
    {
        _checks.Ssl = Certificate(_start.AddDays(3));
        await RunAsync(_start);
        var alert = Assert.Single(await AlertsAsync());

        foreach (var tenant in new[]
        {
            TestTenant.For(_accountB.Id, Guid.CreateVersion7(), Roles.MspAdmin),
            TestTenant.For(_accountA.Id, Guid.CreateVersion7(), Roles.ClientUser),
        })
        {
            await using var context = _database.CreateContext(tenant);
            var service = new AlertService(context, new FixedTime(_start), NullLogger<AlertService>.Instance);
            Assert.Empty((await service.ListPageAsync(null, 1, 25, null, TestContext.Current.CancellationToken)).Items);
            Assert.Equal(0, await service.CountOpenAsync(TestContext.Current.CancellationToken));
            Assert.False(await service.AcknowledgeAsync(alert.Id, TestContext.Current.CancellationToken));
            Assert.False(await service.ResolveAsync(alert.Id, TestContext.Current.CancellationToken));
        }

        Assert.Equal(AlertState.Open, Assert.Single(await AlertsAsync()).State);
    }

    [Fact]
    public async Task RetentionDeletesOldHistoryButKeepsTheLatestSnapshotAndRecentAlerts()
    {
        _checks.Ssl = Certificate(_start.AddDays(3));
        await RunAsync(_start.AddDays(-200));
        await RunAsync(_start.AddDays(-100));
        await RunAsync(_start);

        var tenant = TestTenant.None();
        tenant.SetSystem(_accountA.Id);
        await using var context = _database.CreateContext(tenant);
        var retention = new RetentionService(
            context, Options.Create(new MonitoringOptions { RetentionPeriod = TimeSpan.FromDays(90) }), new FixedTime(_start));

        Assert.Equal(8, await retention.PruneAsync(TestContext.Current.CancellationToken));

        Assert.Equal([_start], await context.SslCertificateSnapshots.Select(s => s.CheckedAt).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Single(await context.Alerts.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await new RetentionService(
            context, Options.Create(new MonitoringOptions { RetentionPeriod = TimeSpan.Zero }), new FixedTime(_start)).PruneAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AccountRetentionOverridesServerDefaultAndCanBeDisabled()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await RunAsync(_start.AddDays(-100), CheckKinds.Ssl);
        await RunAsync(_start, CheckKinds.Ssl);
        var tenant = TestTenant.For(_accountA.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using var context = _database.CreateContext(tenant);
        var settings = new MonitoringSettingsService(context, tenant, TimeProvider.System, NullLogger<MonitoringSettingsService>.Instance);
        var retention = new RetentionService(context, Options.Create(new MonitoringOptions { RetentionPeriod = TimeSpan.Zero }), new FixedTime(_start));

        await settings.SaveFeaturesAsync(new(true, TimeSpan.Zero), cancellationToken);
        Assert.Equal(0, await retention.PruneAsync(cancellationToken));
        await settings.SaveFeaturesAsync(new(true, TimeSpan.FromDays(30)), cancellationToken);
        Assert.Equal(1, await retention.PruneAsync(cancellationToken));
        Assert.Equal([_start], await context.SslCertificateSnapshots.Select(s => s.CheckedAt).ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task RetentionDrainsMultipleBatchesWhileKeepingLatestSnapshot()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = TestTenant.None();
        tenant.SetSystem(_accountA.Id);
        await using var context = _database.CreateContext(tenant);
        var old = _start.AddDays(-100);
        context.SslCertificateSnapshots.AddRange(Enumerable.Range(0, 502)
            .Select(index => new SslCertificateSnapshot(_domain, old.AddMinutes(index), Certificate(_start), false)));
        await context.SaveChangesAsync(cancellationToken);
        var retention = new RetentionService(
            context, Options.Create(new MonitoringOptions { RetentionPeriod = TimeSpan.FromDays(90) }), new FixedTime(_start));

        Assert.Equal(501, await retention.PruneAsync(cancellationToken));
        Assert.Equal([old.AddMinutes(501)], await context.SslCertificateSnapshots.Select(s => s.CheckedAt).ToListAsync(cancellationToken));
    }

    private async Task RunAsync(DateTimeOffset at, CheckKinds kinds = CheckKinds.All)
    {
        var tenant = TestTenant.None();
        tenant.SetSystem(_accountA.Id);
        await using var context = _database.CreateContext(tenant);
        var time = new FixedTime(at);
        using var limiter = new DomainCheckLimiter(Microsoft.Extensions.Options.Options.Create(new MonitoringOptions()));
        var runner = new DomainCheckRunner(context, _checks, _checks, _checks, _checks, new AlertService(context, time, NullLogger<AlertService>.Instance), limiter, time, NullLogger<DomainCheckRunner>.Instance);
        Assert.True(await runner.RunAsync(_domain.Id, kinds, TestContext.Current.CancellationToken));
    }

    private async Task AcknowledgeAsync(Guid id, DateTimeOffset at)
    {
        var tenant = TestTenant.For(_accountA.Id, Guid.CreateVersion7(), Roles.MspOperator);
        await using var context = _database.CreateContext(tenant);
        Assert.True(await new AlertService(context, new FixedTime(at), NullLogger<AlertService>.Instance).AcknowledgeAsync(id, TestContext.Current.CancellationToken));
        Assert.Equal(AlertState.Acknowledged, (await context.Alerts.SingleAsync(a => a.Id == id, TestContext.Current.CancellationToken)).State);
    }

    private async Task<List<Alert>> AlertsAsync()
    {
        var tenant = TestTenant.None();
        tenant.SetSystem(_accountA.Id);
        await using var context = _database.CreateContext(tenant);
        return await context.Alerts.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    }

    private static SmtpSettings Smtp(Guid accountId)
    {
        var settings = new SmtpSettings(accountId);
        settings.Change("smtp.example.com", 587, SmtpSecurity.StartTls, "sender@example.com", null, null);
        return settings;
    }

    private static HttpCheckResult Site(int responseTimeMs, SecurityHeaders? headers = null) =>
        new(true, null)
        {
            StatusCode = 200,
            ResponseTimeMs = responseTimeMs,
            Headers = headers ?? new("max-age=31536000", "default-src 'self'", "nosniff", "no-referrer", "DENY"),
        };

    private static SslCheckResult Certificate(DateTimeOffset notAfter) =>
        new(true, null, "CN=www", "CN=Issuer", notAfter.AddDays(-80), notAfter, "THUMB", ["www.a.example"], true, null, true) { SctCount = 2 };

    private sealed class FakeChecks : ISslCertificateChecker, IDnsChecker, IDomainRegistrationChecker, IHttpChecker
    {
        public SslCheckResult Ssl { get; set; } = Certificate(_start.AddDays(90));

        public HttpCheckResult Http { get; set; } = Site(200);

        Task<HttpCheckResult> IHttpChecker.CheckAsync(string hostname, int port, HttpCheckOptions checkOptions, CancellationToken cancellationToken) =>
            Task.FromResult(Http);

        public Task<SslCheckResult> CheckAsync(string hostname, int port, SslCheckOptions checkOptions, CancellationToken cancellationToken) => Task.FromResult(Ssl);

        Task<DnsCheckResult> IDnsChecker.CheckAsync(string hostname, string registrableDomain, DnsCheckOptions checkOptions, CancellationToken cancellationToken) =>
            Task.FromResult(new DnsCheckResult(true, null, [new("A", "192.0.2.1")]));

        Task<DomainRegistrationResult> IDomainRegistrationChecker.CheckAsync(string registrableDomain, AnalysisOptions checkOptions, CancellationToken cancellationToken) =>
            Task.FromResult(new DomainRegistrationResult(true, null, "Registrar SA", null, null, ["active"]));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
