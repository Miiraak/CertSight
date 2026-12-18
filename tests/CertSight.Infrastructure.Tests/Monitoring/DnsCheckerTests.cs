using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests.Monitoring;

public sealed class DnsCheckerTests
{
    [Fact]
    public async Task UsesConfiguredResolverForEveryRecordType()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var types = new ConcurrentBag<int>();
        var serving = ServeAsync(server, types, null, deadline.Token);

        try
        {
            var result = await CreateChecker(server).CheckAsync("test.invalid", "test.invalid", DnsCheckOptions.Default, deadline.Token);

            Assert.True(result.Succeeded, result.Error);
            Assert.Empty(result.FailedTypes);
            Assert.Equal([1, 2, 5, 6, 15, 16, 28, 43, 257], types.Distinct().Order());
            var record = Assert.Single(result.Records);
            Assert.Equal("A", record.Type);
            Assert.Equal("192.0.2.1", record.Value);
        }
        finally
        {
            await deadline.CancelAsync();
            await serving;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedTypeIsReportedWithoutFailingTheOtherTypes(bool timeout)
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var serving = ServeAsync(server, new ConcurrentBag<int>(), 28, deadline.Token, timeout);

        try
        {
            var result = await CreateChecker(server).CheckAsync("test.invalid", "test.invalid", DnsCheckOptions.Default, deadline.Token);

            Assert.True(result.Succeeded);
            Assert.Equal(["AAAA"], result.FailedTypes);
            Assert.Equal("A", Assert.Single(result.Records).Type);
            Assert.Contains("AAAA", result.Error, StringComparison.Ordinal);
        }
        finally
        {
            await deadline.CancelAsync();
            await serving;
        }
    }

    [Fact]
    public async Task CheckFailsWhenNoRecordTypeCanBeRead()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var serving = ServeAsync(server, new ConcurrentBag<int>(), -1, deadline.Token);

        try
        {
            var result = await CreateChecker(server).CheckAsync("test.invalid", "test.invalid", DnsCheckOptions.Default, deadline.Token);

            Assert.False(result.Succeeded);
            Assert.Empty(result.Records);
            Assert.Contains("Monitoring:DnsServers", result.Error, StringComparison.Ordinal);
        }
        finally
        {
            await deadline.CancelAsync();
            await serving;
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1.1.1.1")]
    [InlineData("192.168.1.1:5353")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("[2606:4700:4700::1111]:53")]
    public void AcceptsDefaultOrIpResolversWithOptionalPorts(string? server)
    {
        using var services = CreateServices(server);
        Assert.NotNull(services.GetRequiredService<CertSight.Core.Monitoring.IDnsChecker>());
    }

    [Theory]
    [InlineData("resolver.example")]
    [InlineData("192.168.1.1:65536")]
    [InlineData("")]
    public void RejectsInvalidResolvers(string server)
    {
        using var services = CreateServices(server);
        var error = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<MonitoringOptions>>().Value);
        Assert.Contains("Monitoring:DnsServers", error.Message, StringComparison.Ordinal);
    }

    private static ServiceProvider CreateServices(string? server) =>
        new ServiceCollection().AddCertSightMonitoring(new ConfigurationBuilder()
            .AddInMemoryCollection(server is null ? [] : new Dictionary<string, string?> { ["Monitoring:DnsServers:0"] = server })
            .Build()).BuildServiceProvider();

    private static DnsChecker CreateChecker(UdpClient server) => new(
        Options.Create(new MonitoringOptions
        {
            DnsServers = [server.Client.LocalEndPoint!.ToString()!],
            CheckTimeout = TimeSpan.FromSeconds(3),
        }),
        new ServerNetworkPolicy(_ => Task.FromResult(false)));

    private static async Task ServeAsync(
        UdpClient server, ConcurrentBag<int> types, int? failingType, CancellationToken cancellationToken, bool dropFailingType = false)
    {
        try
        {
            while (true)
            {
                var request = await server.ReceiveAsync(cancellationToken);
                var offset = 12;
                while (request.Buffer[offset] != 0)
                {
                    offset += request.Buffer[offset] + 1;
                }

                offset++;
                var type = (request.Buffer[offset] << 8) | request.Buffer[offset + 1];
                var response = request.Buffer[..(offset + 4)];
                types.Add(type);
                if (dropFailingType && type == failingType)
                {
                    continue;
                }

                response[2] = 0x81;
                response[3] = type == failingType || failingType == -1 ? (byte)0x82 : (byte)0x80;
                response[10] = 0;
                response[11] = 0;
                if (type == 1)
                {
                    response[7] = 1;
                    response = [.. response, 0xC0, 0x0C, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, 192, 0, 2, 1];
                }

                await server.SendAsync(response, request.RemoteEndPoint, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }
}
