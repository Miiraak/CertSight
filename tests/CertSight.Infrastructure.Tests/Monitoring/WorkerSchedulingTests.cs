using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using CertSight.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests.Monitoring;

[Trait("Category", "Integration")]
public sealed class WorkerSchedulingTests
{
    [Fact]
    public async Task TwoWorkersNeverRunTheSameDomainAtOnceEvenWhenItsLeaseExpires()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var clock = new FixedTime(now);
        var account = new MspAccount("MSP", now);
        var organization = new Organization(account.Id, "Client");
        var domain = new MonitoredDomain(account.Id, organization.Id, "www.client.ch", 443, "client.ch");
        await using (var context = database.CreateContext())
        {
            context.AddRange(account, organization, domain,
                new DomainMonitor(account.Id, domain.Id, CheckKinds.Ssl, 360, now),
                new DomainMonitor(account.Id, domain.Id, CheckKinds.Dns, 360, now),
                new DomainMonitor(account.Id, domain.Id, CheckKinds.Registration, 1440, now), WebsiteMonitor(account.Id, domain.Id, now));
            await context.SaveChangesAsync(cancellationToken);
        }

        var checks = new BlockingChecks();
        using var provider = CreateServices(database, clock, checks);
        var scheduler1 = CreateScheduler(provider, clock);
        var scheduler2 = CreateScheduler(provider, clock);
        var running = scheduler1.RunDueChecksAsync(cancellationToken);
        await checks.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

        clock.Now = now.AddHours(1);
        Assert.Equal(0, await scheduler2.RunDueChecksAsync(cancellationToken));
        Assert.Equal(1, checks.SslCalls);
        checks.Release.TrySetResult();
        Assert.Equal(1, await running);

        var tenant = TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using var verify = database.CreateContext(tenant);
        Assert.Equal(1, await verify.SslCertificateSnapshots.CountAsync(cancellationToken));
        Assert.Equal(1, await verify.DnsRecordSnapshots.CountAsync(cancellationToken));
        Assert.Equal(1, await verify.DomainRegistrationSnapshots.CountAsync(cancellationToken));
        var monitors = await verify.DomainMonitors.ToDictionaryAsync(m => m.Kind, cancellationToken);
        Assert.All(monitors.Values, m => Assert.Null(m.LeaseId));
        Assert.Equal(clock.Now.AddHours(6), monitors[CheckKinds.Ssl].NextRunAt);
        Assert.Equal(clock.Now.AddHours(24), monitors[CheckKinds.Registration].NextRunAt);

        clock.Now = clock.Now.AddHours(6);
        Assert.Equal(1, await scheduler2.RunDueChecksAsync(cancellationToken));
        Assert.Equal(2, checks.SslCalls);
        Assert.Equal(1, checks.RegistrationCalls);
    }

    [Fact]
    public async Task TwoHostedWorkersDoNotDuplicateChecks()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var account = new MspAccount("MSP", now);
        var organization = new Organization(account.Id, "Client");
        var domain = new MonitoredDomain(account.Id, organization.Id, "www.client.ch", 443, "client.ch");
        await using (var context = database.CreateContext())
        {
            context.AddRange(account, organization, domain,
                new DomainMonitor(account.Id, domain.Id, CheckKinds.Ssl, 360, now),
                new DomainMonitor(account.Id, domain.Id, CheckKinds.Dns, 360, now),
                new DomainMonitor(account.Id, domain.Id, CheckKinds.Registration, 1440, now), WebsiteMonitor(account.Id, domain.Id, now));
            await context.SaveChangesAsync(cancellationToken);
        }

        var checks = new BlockingChecks();
        using var provider = CreateServices(database, TimeProvider.System, checks);
        var factory = provider.GetRequiredService<IServiceScopeFactory>();
        var heartbeat = new WorkerHeartbeatService(factory, TimeProvider.System);
        var settings = provider.GetRequiredService<IOptions<MonitoringOptions>>();
        await heartbeat.StartAsync("test", "test", settings.Value.HeartbeatInterval, settings.Value.PollInterval, cancellationToken);
        using var worker1 = CreateWorker(factory, heartbeat, CreateScheduler(provider, TimeProvider.System), settings);
        using var worker2 = CreateWorker(factory, heartbeat, CreateScheduler(provider, TimeProvider.System), settings);
        await worker1.StartAsync(cancellationToken);
        await worker2.StartAsync(cancellationToken);
        try
        {
            await checks.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
            Assert.Equal(1, checks.SslCalls);
            checks.Release.TrySetResult();

            var tenant = TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (true)
            {
                await using var context = database.CreateContext(tenant);
                if (await context.SslCertificateSnapshots.CountAsync(timeout.Token) == 1
                    && await context.DomainMonitors.AllAsync(m => m.LeaseId == null, timeout.Token))
                {
                    break;
                }

                await Task.Delay(50, timeout.Token);
            }

            Assert.Equal(1, checks.SslCalls);
            Assert.Equal(1, checks.RegistrationCalls);
        }
        finally
        {
            checks.Release.TrySetResult();
            await worker1.StopAsync(CancellationToken.None);
            await worker2.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task CycleProcessesLaterBatchesAndStopReleasesAnInFlightLease()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var clock = new FixedTime(now);
        var account = new MspAccount("MSP", now);
        var organization = new Organization(account.Id, "Client");
        await using (var context = database.CreateContext())
        {
            context.AddRange(account, organization);
            for (var i = 0; i < 3; i++)
            {
                var domain = new MonitoredDomain(account.Id, organization.Id, $"site-{i}.client.ch", 443, "client.ch");
                context.AddRange(domain,
                    new DomainMonitor(account.Id, domain.Id, CheckKinds.Ssl, 360, now),
                    new DomainMonitor(account.Id, domain.Id, CheckKinds.Dns, 360, now),
                    new DomainMonitor(account.Id, domain.Id, CheckKinds.Registration, 1440, now), WebsiteMonitor(account.Id, domain.Id, now));
            }
            await context.SaveChangesAsync(cancellationToken);
        }

        var blocking = new BlockingChecks();
        using (var provider = CreateServices(database, clock, blocking, parallelism: 1))
        {
            var factory = provider.GetRequiredService<IServiceScopeFactory>();
            var heartbeat = new WorkerHeartbeatService(factory, clock);
            using var worker = CreateWorker(factory, heartbeat, CreateScheduler(provider, clock),
                provider.GetRequiredService<IOptions<MonitoringOptions>>());
            await worker.StartAsync(cancellationToken);
            try
            {
                await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                clock.Now = now.AddSeconds(1);
            }
            finally
            {
                await worker.StopAsync(cancellationToken);
            }
            var status = await heartbeat.GetStatusAsync(cancellationToken);
            Assert.False(status.Busy);
            Assert.Equal(clock.Now.UtcTicks / 10, status.LastSeenAt?.UtcTicks / 10);
        }

        var released = new BlockingChecks();
        released.Release.TrySetResult();
        using var retryProvider = CreateServices(database, clock, released, parallelism: 1);
        Assert.Equal(3, await CreateScheduler(retryProvider, clock).RunDueChecksAsync(cancellationToken));
        Assert.Equal(3, released.SslCalls);
    }

    [Fact]
    public async Task ExpiredLeaseIsRecoveredAndManualRequestsRespectEnabledKinds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var clock = new FixedTime(now);
        var account = new MspAccount("MSP", now);
        var organization = new Organization(account.Id, "Client");
        var domain = new MonitoredDomain(account.Id, organization.Id, "www.client.ch", 443, "client.ch");
        domain.RequestCheck(now);
        var ssl = new DomainMonitor(account.Id, domain.Id, CheckKinds.Ssl, 360, now.AddDays(1));
        ssl.SetLease(Guid.NewGuid(), now.AddHours(1));
        var dns = new DomainMonitor(account.Id, domain.Id, CheckKinds.Dns, 360, now.AddDays(1));
        dns.Disable();
        await using (var context = database.CreateContext())
        {
            context.AddRange(account, organization, domain, ssl, dns,
                new DomainMonitor(account.Id, domain.Id, CheckKinds.Registration, 1440, now.AddDays(1)), WebsiteMonitor(account.Id, domain.Id, now.AddDays(1)));
            await context.SaveChangesAsync(cancellationToken);
        }

        var checks = new BlockingChecks();
        checks.Release.TrySetResult();
        using var provider = CreateServices(database, clock, checks);
        var scheduler = CreateScheduler(provider, clock);
        Assert.Equal(0, await scheduler.RunDueChecksAsync(cancellationToken));
        clock.Now = now.AddHours(1);
        Assert.Equal(1, await scheduler.RunDueChecksAsync(cancellationToken));
        Assert.Equal(1, checks.SslCalls);
        Assert.Equal(1, checks.RegistrationCalls);
        var tenant = TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using var verify = database.CreateContext(tenant);
        Assert.Empty(await verify.DnsRecordSnapshots.ToListAsync(cancellationToken));
        Assert.Null((await verify.MonitoredDomains.SingleAsync(cancellationToken)).CheckRequestedAt);
        Assert.Equal(0, await scheduler.RunDueChecksAsync(cancellationToken));
    }

    [Fact]
    public async Task ManualChecksRescheduleTheirKinds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var clock = new FixedTime(now);
        var account = new MspAccount("MSP", now);
        var organization = new Organization(account.Id, "Client");
        var domain = new MonitoredDomain(account.Id, organization.Id, "www.client.ch", 443, "client.ch");
        await using (var context = database.CreateContext())
        {
            context.AddRange(account, organization, domain,
                new DomainMonitor(account.Id, domain.Id, CheckKinds.Ssl, 360, now),
                new DomainMonitor(account.Id, domain.Id, CheckKinds.Dns, 360, now),
                new DomainMonitor(account.Id, domain.Id, CheckKinds.Registration, 1440, now), WebsiteMonitor(account.Id, domain.Id, now));
            await context.SaveChangesAsync(cancellationToken);
        }

        var checks = new BlockingChecks();
        checks.Release.TrySetResult();
        using var provider = CreateServices(database, clock, checks);
        await using (var scope = provider.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(account.Id);
            Assert.True(await scope.ServiceProvider.GetRequiredService<DomainCheckRunner>()
                .RunAsync(domain.Id, CheckKinds.All, cancellationToken));
        }

        Assert.Equal(0, await CreateScheduler(provider, clock).RunDueChecksAsync(cancellationToken));
        var tenant = TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using (var context = database.CreateContext(tenant))
        {
            var settings = new MonitoringSettingsService(context, tenant, clock, NullLogger<MonitoringSettingsService>.Instance);
            await settings.SaveAsync(new(60, true, true, true), cancellationToken);
        }

        clock.Now = now.AddMinutes(59);
        Assert.Equal(0, await CreateScheduler(provider, clock).RunDueChecksAsync(cancellationToken));
        clock.Now = now.AddHours(1);
        Assert.Equal(1, await CreateScheduler(provider, clock).RunDueChecksAsync(cancellationToken));
        Assert.Equal(2, checks.SslCalls);
        Assert.Equal(1, checks.RegistrationCalls);
    }

    // Created with every domain and disabled until the account enables the website check.
    private static DomainMonitor WebsiteMonitor(Guid accountId, Guid domainId, DateTimeOffset nextRunAt)
    {
        var monitor = new DomainMonitor(accountId, domainId, CheckKinds.Http, 360, nextRunAt);
        monitor.Disable();
        return monitor;
    }

    private static ServiceProvider CreateServices(TestDatabase database, TimeProvider clock, BlockingChecks checks, int parallelism = 8) =>
        new ServiceCollection()
            .AddLogging()
            .AddOptions()
            .AddSingleton(Options.Create(new MonitoringOptions
            {
                PollInterval = TimeSpan.FromMilliseconds(100),
                HeartbeatInterval = TimeSpan.FromSeconds(1),
                CheckTimeout = TimeSpan.FromSeconds(10),
                MaxParallelChecks = parallelism,
            }))
            .AddSingleton(clock)
            .AddSingleton<ISslCertificateChecker>(checks)
            .AddSingleton<IDnsChecker>(checks)
            .AddSingleton<IDomainRegistrationChecker>(checks)
            .AddSingleton<IHttpChecker>(checks)
            .AddScoped<TenantContext>()
            .AddScoped<ITenantContext>(p => p.GetRequiredService<TenantContext>())
            .AddDbContext<CertSightDbContext>(o => o.UseNpgsql(database.ConnectionString))
            .AddScoped<AlertService>()
            .AddSingleton<DomainCheckLimiter>()
            .AddScoped<DomainCheckRunner>()
            .AddScoped<RetentionService>()
            .BuildServiceProvider();

    private static DueCheckScheduler CreateScheduler(IServiceProvider provider, TimeProvider clock) =>
        new(provider.GetRequiredService<IServiceScopeFactory>(), provider.GetRequiredService<IOptions<MonitoringOptions>>(),
            clock, NullLogger<DueCheckScheduler>.Instance);

    private static MonitoringWorker CreateWorker(
        IServiceScopeFactory factory, WorkerHeartbeatService heartbeat, DueCheckScheduler scheduler, IOptions<MonitoringOptions> options) =>
        new(factory, heartbeat, new FakeApplicationLifetime(), scheduler,
            new NotificationScheduler(factory, options, TimeProvider.System, NullLogger<NotificationScheduler>.Instance), options,
            TimeProvider.System, NullLogger<MonitoringWorker>.Instance);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class BlockingChecks : ISslCertificateChecker, IDnsChecker, IDomainRegistrationChecker, IHttpChecker
    {
        Task<HttpCheckResult> IHttpChecker.CheckAsync(string hostname, int port, HttpCheckOptions checkOptions, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpCheckResult(true, null));

        private int _sslCalls;
        private int _registrationCalls;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int SslCalls => Volatile.Read(ref _sslCalls);
        public int RegistrationCalls => Volatile.Read(ref _registrationCalls);

        public async Task<SslCheckResult> CheckAsync(string hostname, int port, SslCheckOptions checkOptions, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _sslCalls);
            Started.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return SslCheckResult.Failure("test");
        }

        public Task<DnsCheckResult> CheckAsync(string hostname, string registrableDomain, DnsCheckOptions checkOptions, CancellationToken cancellationToken) =>
            Task.FromResult(new DnsCheckResult(true, null, []));

        Task<DomainRegistrationResult> IDomainRegistrationChecker.CheckAsync(string registrableDomain, AnalysisOptions checkOptions, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _registrationCalls);
            return Task.FromResult(new DomainRegistrationResult(true, null, null, null, null, []));
        }
    }

    private sealed class FakeApplicationLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

}
