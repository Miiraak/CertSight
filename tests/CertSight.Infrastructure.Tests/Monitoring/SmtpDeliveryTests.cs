using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using CertSight.Worker;
using MailKit.Net.Smtp;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests.Monitoring;

[Trait("Category", "Integration")]
public sealed class SmtpDeliveryTests
{
    [Fact]
    public async Task DisabledNotificationsPausePendingAlertsUntilReenabled()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var account = new MspAccount("MSP", now);
        var organization = new Organization(account.Id, "Client");
        var smtp = new SmtpSettings(account.Id);
        smtp.Change("127.0.0.1", 587, SmtpSecurity.StartTls, "sender@example.com", null, null);
        var features = new MonitoringSettings(account.Id);
        features.ChangeFeatures(false, null);
        var message = new NotificationMessage(account.Id, organization.Id, "recipient@example.com", "Alerte", "Message", now);
        await using (var context = database.CreateContext())
        {
            context.AddRange(account, organization, smtp, features, message);
            await context.SaveChangesAsync(cancellationToken);
        }

        var options = new MonitoringOptions { AllowPrivateAddresses = false };
        using var provider = CreateServices(database, options, new EphemeralDataProtectionProvider(), () => new SmtpClient());
        var scheduler = new NotificationScheduler(provider.GetRequiredService<IServiceScopeFactory>(), Options.Create(options),
            new FixedTime(now), NullLogger<NotificationScheduler>.Instance);
        var tenant = TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin);

        await scheduler.ProcessAsync(cancellationToken);
        await using (var context = database.CreateContext(tenant))
        {
            Assert.Equal(0, (await context.NotificationMessages.SingleAsync(cancellationToken)).AttemptCount);
            (await context.MonitoringSettings.SingleAsync(cancellationToken)).ChangeFeatures(true, null);
            await context.SaveChangesAsync(cancellationToken);
        }

        await scheduler.ProcessAsync(cancellationToken);
        await using var check = database.CreateContext(tenant);
        Assert.Equal(1, (await check.NotificationMessages.SingleAsync(cancellationToken)).AttemptCount);
    }

    [Theory]
    [InlineData(SmtpSecurity.None)]
    [InlineData(SmtpSecurity.Tls)]
    [InlineData(SmtpSecurity.StartTls)]
    public async Task OutboxRetriesAndSendsThroughGuardedSmtpServerOnlyOnce(SmtpSecurity security)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var server = new TestSmtpServer(security);
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var clock = new FixedTime(now);
        var account = new MspAccount("MSP", now);
        var protector = new EphemeralDataProtectionProvider();
        var settings = new SmtpSettings(account.Id);
        settings.Change("127.0.0.1", server.Port, security, "sender@example.com", "smtp-user",
            protector.CreateProtector(SmtpSettingsService.PasswordPurpose).Protect("smtp-test-password"));
        var message = new NotificationMessage(account.Id, null, "recipient@example.com", "CertSight test", "Hello from CertSight", now);
        await using (var context = database.CreateContext())
        {
            context.AddRange(account, settings, message);
            await context.SaveChangesAsync(cancellationToken);
        }

        var options = new MonitoringOptions { AllowPrivateAddresses = false, CheckTimeout = TimeSpan.FromSeconds(10) };
        using var provider = CreateServices(database, options, protector, server.CreateClient);
        var factory = provider.GetRequiredService<IServiceScopeFactory>();
        var scheduler1 = new NotificationScheduler(factory, Options.Create(options), clock, NullLogger<NotificationScheduler>.Instance);
        var scheduler2 = new NotificationScheduler(factory, Options.Create(options), clock, NullLogger<NotificationScheduler>.Instance);

        await scheduler1.ProcessAsync(cancellationToken);
        var tenant = TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using (var context = database.CreateContext(tenant))
        {
            var failed = await context.NotificationMessages.SingleAsync(cancellationToken);
            Assert.True(failed.LastAttemptFailed);
            Assert.Equal(NotificationFailure.HostRejected, failed.LastFailure);
            Assert.Equal(1, failed.AttemptCount);
            Assert.Null(failed.SentAt);
            Assert.Equal(now.AddMinutes(1), failed.NextAttemptAt);
        }

        options.AllowPrivateAddresses = true;
        clock.Now = now.AddMinutes(1);
        await Task.WhenAll(scheduler1.ProcessAsync(cancellationToken), scheduler2.ProcessAsync(cancellationToken));
        var received = await server.Received.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        Assert.Contains("recipient@example.com", received, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Hello from CertSight", received, StringComparison.Ordinal);
        Assert.Equal("\0smtp-user\0smtp-test-password", await server.Authentication.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken));
        await using (var context = database.CreateContext(tenant))
        {
            var sent = await context.NotificationMessages.SingleAsync(cancellationToken);
            Assert.Equal(clock.Now, sent.SentAt);
            Assert.False(sent.LastAttemptFailed);
            Assert.Equal(1, sent.AttemptCount);
            Assert.Null(sent.LeaseId);
        }

        await scheduler1.ProcessAsync(cancellationToken);
        Assert.Equal(1, server.Messages);

        clock.Now = now.AddDays(100);
        await using (var context = database.CreateContext(tenant))
        {
            context.NotificationMessages.Add(new NotificationMessage(
                account.Id, null, "pending@example.com", "Pending", "Pending message", now));
            await context.SaveChangesAsync(cancellationToken);
            Assert.Equal(1, await new RetentionService(context, Options.Create(options), clock).PruneAsync(cancellationToken));
            Assert.Equal("pending@example.com", (await context.NotificationMessages.SingleAsync(cancellationToken)).Recipient);
        }
    }

    [Fact]
    public async Task PermanentRejectionIsAbandonedUntilRetriedWhileUnconfiguredAccountsWait()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var server = new TestSmtpServer(SmtpSecurity.Tls, recipientReply: "550 5.1.1 No such user");
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var clock = new FixedTime(now);
        var configured = new MspAccount("MSP A", now);
        var unconfigured = new MspAccount("MSP B", now);
        var settings = new SmtpSettings(configured.Id);
        settings.Change("127.0.0.1", server.Port, SmtpSecurity.Tls, "sender@example.com", null, null);
        await using (var context = database.CreateContext())
        {
            context.AddRange(configured, unconfigured, settings,
                new NotificationMessage(configured.Id, null, "unknown@example.com", "Test", "Body", now),
                new NotificationMessage(unconfigured.Id, null, "waiting@example.com", "Test", "Body", now));
            await context.SaveChangesAsync(cancellationToken);
        }

        var options = new MonitoringOptions { AllowPrivateAddresses = true, CheckTimeout = TimeSpan.FromSeconds(10) };
        using var provider = CreateServices(database, options, new EphemeralDataProtectionProvider(), server.CreateClient);
        var scheduler = new NotificationScheduler(provider.GetRequiredService<IServiceScopeFactory>(), Options.Create(options),
            clock, NullLogger<NotificationScheduler>.Instance);
        await scheduler.ProcessAsync(cancellationToken);
        clock.Now = now.AddDays(1);
        await scheduler.ProcessAsync(cancellationToken);

        var tenantA = TestTenant.For(configured.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using (var context = database.CreateContext(TestTenant.For(unconfigured.Id, Guid.NewGuid(), Roles.MspAdmin)))
        {
            var waiting = await context.NotificationMessages.SingleAsync(cancellationToken);
            Assert.Equal(NotificationStatus.Pending, waiting.Status);
            Assert.Equal(0, waiting.AttemptCount);
        }

        await using (var context = database.CreateContext(tenantA))
        {
            var rejected = await context.NotificationMessages.SingleAsync(cancellationToken);
            Assert.Equal(NotificationStatus.Abandoned, rejected.Status);
            Assert.Equal(NotificationFailure.RecipientRejected, rejected.LastFailure);
            Assert.Equal(1, rejected.AttemptCount);

            var outbox = new NotificationOutboxService(context, tenantA, clock, NullLogger<NotificationOutboxService>.Instance);
            var listed = Assert.Single(await outbox.ListRecentAsync(cancellationToken));
            Assert.Equal((NotificationStatus.Abandoned, NotificationFailure.RecipientRejected), (listed.Status, listed.LastFailure));
            Assert.Equal(1, await outbox.CountFailedAsync(cancellationToken));
            Assert.Equal(1, await outbox.RetryFailedAsync(cancellationToken));
        }

        await using (var context = database.CreateContext(tenantA))
        {
            var retried = await context.NotificationMessages.SingleAsync(cancellationToken);
            Assert.Equal(NotificationStatus.Pending, retried.Status);
            Assert.Equal(0, retried.AttemptCount);
            Assert.Equal(clock.Now, retried.NextAttemptAt);
        }
    }

    [Fact]
    public async Task TestMessagesAreThrottledAndSavingSettingsRetriesFailuresAtOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var clock = new FixedTime(now);
        var account = new MspAccount("MSP", now);
        var settings = new SmtpSettings(account.Id);
        settings.Change("smtp.example.com", 587, SmtpSecurity.StartTls, "sender@example.com", null, null);
        var failed = new NotificationMessage(account.Id, null, "old@example.com", "Old", "Body", now.AddHours(-1));
        for (var attempt = 0; attempt < 4; attempt++)
        {
            failed.MarkFailed(now, NotificationFailure.AuthenticationFailed);
        }

        Assert.True(failed.NextAttemptAt > now + NotificationOutboxService.TestInterval);
        await using (var context = database.CreateContext())
        {
            context.AddRange(account, settings, failed);
            await context.SaveChangesAsync(cancellationToken);
        }

        var tenant = TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using var tenantContext = database.CreateContext(tenant);
        var outbox = new NotificationOutboxService(tenantContext, tenant, clock, NullLogger<NotificationOutboxService>.Instance);
        Assert.Equal(NotificationTestResult.Queued, await outbox.QueueTestAsync("test@example.com", cancellationToken));
        Assert.Equal(NotificationTestResult.TooFrequent, await outbox.QueueTestAsync("test@example.com", cancellationToken));
        clock.Now = now + NotificationOutboxService.TestInterval;
        Assert.Equal(NotificationTestResult.Queued, await outbox.QueueTestAsync("test@example.com", cancellationToken));

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["DataProtection:KeysPath"] = "/configured/keys" }).Build();
        var service = new SmtpSettingsService(tenantContext, tenant, new EphemeralDataProtectionProvider(), configuration, clock,
            NullLogger<SmtpSettingsService>.Instance);
        Assert.Equal(SmtpSettingsResult.Saved, await service.SaveAsync(
            "smtp.example.com", 587, SmtpSecurity.StartTls, "sender@example.com", "Supervision", null, null, cancellationToken));
        Assert.Equal(clock.Now, (await tenantContext.NotificationMessages.AsNoTracking()
            .SingleAsync(m => m.Id == failed.Id, cancellationToken)).NextAttemptAt);
        Assert.Equal("Supervision", (await service.GetAsync(cancellationToken))?.SenderName);

        Assert.True(await service.DeleteAsync(cancellationToken));
        Assert.Null(await service.GetAsync(cancellationToken));
        Assert.Equal(NotificationTestResult.SmtpNotConfigured, await outbox.QueueTestAsync("test@example.com", cancellationToken));
    }

    private static ServiceProvider CreateServices(
        TestDatabase database, MonitoringOptions options, IDataProtectionProvider protector, Func<SmtpClient> createClient) =>
        new ServiceCollection()
            .AddLogging()
            .AddOptions()
            .AddSingleton(Options.Create(options))
            .AddSingleton(new ServerNetworkPolicy(_ => Task.FromResult(options.AllowPrivateAddresses)))
            .AddSingleton(protector)
            .AddSingleton<ISmtpClientFactory>(new TestSmtpClientFactory(createClient))
            .AddScoped<TenantContext>()
            .AddScoped<ITenantContext>(p => p.GetRequiredService<TenantContext>())
            .AddDbContext<CertSightDbContext>(o => o.UseNpgsql(database.ConnectionString))
            .AddScoped<SmtpTransport>()
            .BuildServiceProvider();

    private sealed class TestSmtpClientFactory(Func<SmtpClient> createClient) : ISmtpClientFactory
    {
        public SmtpClient Create() => createClient();
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class TestSmtpServer : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly X509Certificate2 _certificate;
        private readonly Task _serve;
        private readonly SmtpSecurity _security;
        private readonly string _recipientReply;
        private int _messages;

        public TestSmtpServer(SmtpSecurity security, string recipientReply = "250 OK")
        {
            _security = security;
            _recipientReply = recipientReply;
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            _certificate = X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _serve = ServeAsync(_stop.Token);
        }

        public int Port { get; }
        public int Messages => Volatile.Read(ref _messages);
        public TaskCompletionSource<string> Received { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string> Authentication { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SmtpClient CreateClient() => new()
        {
            ServerCertificateValidationCallback = (_, certificate, _, _) =>
                certificate is not null && certificate.GetCertHashString() == _certificate.GetCertHashString(),
        };

        private async Task ServeAsync(CancellationToken cancellationToken)
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync(cancellationToken);
                await using var network = client.GetStream();
                if (_security == SmtpSecurity.StartTls)
                {
                    using var plainReader = new StreamReader(network, Encoding.ASCII, leaveOpen: true);
                    await using var plainWriter = new StreamWriter(network, Encoding.ASCII, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
                    await plainWriter.WriteLineAsync("220 localhost ESMTP");
                    Assert.StartsWith("EHLO ", await plainReader.ReadLineAsync(cancellationToken), StringComparison.OrdinalIgnoreCase);
                    await plainWriter.WriteLineAsync("250-localhost\r\n250 STARTTLS");
                    Assert.Equal("STARTTLS", await plainReader.ReadLineAsync(cancellationToken), ignoreCase: true);
                    await plainWriter.WriteLineAsync("220 Begin TLS");
                }

                if (_security == SmtpSecurity.None)
                {
                    using var reader = new StreamReader(network, Encoding.ASCII, leaveOpen: true);
                    await using var writer = new StreamWriter(network, Encoding.ASCII, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
                    await writer.WriteLineAsync("220 localhost ESMTP");
                    await HandleSessionAsync(reader, writer, cancellationToken);
                }
                else
                {
                    await using var tls = new SslStream(network);
                    await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _certificate,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    }, cancellationToken);
                    using var reader = new StreamReader(tls, Encoding.ASCII, leaveOpen: true);
                    await using var writer = new StreamWriter(tls, Encoding.ASCII, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
                    if (_security == SmtpSecurity.Tls)
                    {
                        await writer.WriteLineAsync("220 localhost ESMTP");
                    }

                    await HandleSessionAsync(reader, writer, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (IOException)
            {
                // The client may drop the connection without QUIT after a rejected command.
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            await _serve;
            _certificate.Dispose();
            _stop.Dispose();
        }

        private async Task HandleSessionAsync(StreamReader reader, StreamWriter writer, CancellationToken cancellationToken)
        {
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                if (line.StartsWith("EHLO ", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("250-localhost\r\n250-AUTH PLAIN\r\n250 SIZE 1048576");
                }
                else if (line.StartsWith("AUTH PLAIN", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = line.Split(' ', 3);
                    if (parts.Length < 3)
                    {
                        await writer.WriteLineAsync("334 ");
                        parts = ["AUTH", "PLAIN", await reader.ReadLineAsync(cancellationToken) ?? ""];
                    }

                    Authentication.TrySetResult(Encoding.UTF8.GetString(Convert.FromBase64String(parts[2])));
                    await writer.WriteLineAsync("235 Authenticated");
                }
                else if (line.StartsWith("MAIL FROM:", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("250 OK");
                }
                else if (line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync(_recipientReply);
                }
                else if (line.Equals("DATA", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("354 End with dot");
                    var data = new StringBuilder();
                    while (await reader.ReadLineAsync(cancellationToken) is { } content && content != ".")
                    {
                        data.AppendLine(content);
                    }

                    Interlocked.Increment(ref _messages);
                    Received.TrySetResult(data.ToString());
                    await writer.WriteLineAsync("250 Queued");
                }
                else if (line.Equals("QUIT", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("221 Bye");
                    break;
                }
                else
                {
                    await writer.WriteLineAsync("250 OK");
                }
            }
        }
    }
}
