using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Monitoring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests.Monitoring;

public sealed class SslCertificateCheckerTests
{
    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("192.168.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("::1", false)]
    [InlineData("::2", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("::ffff:93.184.216.34", true)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("2001::1", false)]
    [InlineData("2002:7f00:1::1", false)]
    [InlineData("2001:db8::1", false)]
    [InlineData("93.184.216.34", true)]
    [InlineData("2606:4700::1111", true)]
    public void GuardAcceptsOnlyPublicAddresses(string address, bool expected) =>
        Assert.Equal(expected, NetworkGuard.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task RefusesPrivateAddressesByDefault()
    {
        var checker = new SslCertificateChecker(Options.Create(new MonitoringOptions()), new ServerNetworkPolicy(_ => Task.FromResult(false)));
        var result = await checker.CheckAsync("localhost", 443, SslCheckOptions.Default, TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task CapturesCertificateEvenWhenItIsUntrustedAndForAnotherName()
    {
        using var certificate = CreateSelfSigned("other.example");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = ServeOnceAsync(listener, certificate);

        var checker = new SslCertificateChecker(Options.Create(new MonitoringOptions()), new ServerNetworkPolicy(_ => Task.FromResult(true)));
        var result = await checker.CheckAsync("localhost", ((IPEndPoint)listener.LocalEndpoint).Port, SslCheckOptions.Default, TestContext.Current.CancellationToken);
        await server;

        Assert.True(result.Succeeded);
        Assert.Contains("CN=other.example", result.Subject);
        Assert.Equal(certificate.GetCertHashString(HashAlgorithmName.SHA256), result.Thumbprint);
        Assert.Equal(["other.example"], result.SubjectAlternativeNames);
        Assert.False(result.ChainValid);
        Assert.False(result.HostnameMatches);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ServerNetworkSettingImmediatelyControlsGuardedTlsConnections()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:CertSight"] = database.ConnectionString,
        }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddCertSightDatabase(configuration);
        await using var provider = services.BuildServiceProvider();
        var checker = provider.GetRequiredService<ISslCertificateChecker>();
        await using var scope = provider.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<ServerSettingsService>();
        using var certificate = CreateSelfSigned("localhost");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var blocked = await checker.CheckAsync("localhost", port, SslCheckOptions.Default, cancellationToken);
        Assert.False(blocked.Succeeded);
        Assert.Contains("adresse privée", blocked.Error, StringComparison.Ordinal);
        Assert.False(listener.Pending());

        await settings.SetAllowPrivateAddressesAsync(true, null, cancellationToken);
        var server = ServeOnceAsync(listener, certificate);
        var allowed = await checker.CheckAsync("localhost", port, SslCheckOptions.Default, cancellationToken);
        await server;
        Assert.True(allowed.Succeeded);

        await settings.SetAllowPrivateAddressesAsync(false, null, cancellationToken);
        var blockedAgain = await checker.CheckAsync("localhost", port, SslCheckOptions.Default, cancellationToken);
        Assert.False(blockedAgain.Succeeded);
        Assert.Contains("adresse privée", blockedAgain.Error, StringComparison.Ordinal);
        Assert.False(listener.Pending());
    }

    private static async Task ServeOnceAsync(TcpListener listener, X509Certificate2 certificate)
    {
        using var client = await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
        using var ssl = new SslStream(client.GetStream());
        await ssl.AuthenticateAsServerAsync(certificate);
    }

    private static X509Certificate2 CreateSelfSigned(string name)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var sans = new SubjectAlternativeNameBuilder();
        sans.AddDnsName(name);
        request.CertificateExtensions.Add(sans.Build());
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
    }
}
