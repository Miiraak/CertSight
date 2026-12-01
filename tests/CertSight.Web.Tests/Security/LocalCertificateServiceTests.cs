using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CertSight.Infrastructure.Monitoring;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CertSight.Web.Tests.Security;

public sealed class LocalCertificateServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"certsight-https-{Guid.NewGuid():N}");

    [Fact]
    public async Task KestrelPresentsTheRenewedCertificateOnNewTlsConnections()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = CreateOptions();
        string storedThumbprint;
        using (var stored = CreateService(options))
        {
            storedThumbprint = stored.GetCertificate().Thumbprint;
        }

        await using var factory = new CertSightWebApplicationFactory(
            CertSightWebApplicationFactory.UnusedConnectionString, configureTestServices: services =>
                services.Configure<LocalHttpsOptions>(configured =>
                {
                    configured.Enabled = options.Enabled;
                    configured.CertificatePath = options.CertificatePath;
                    configured.Password = options.Password;
                }));
        factory.UseKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps()));
        factory.StartServer();
        var addresses = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        Assert.NotNull(addresses);
        var address = new Uri(Assert.Single(addresses.Addresses));
        var service = factory.Services.GetRequiredService<LocalCertificateService>();

        var original = await ReadThumbprintAsync(address, service.GetCertificate().Thumbprint, cancellationToken);
        Assert.Equal(storedThumbprint, original);
        Assert.Equal(service.GetCertificate().Thumbprint, original);
        service.Generate("localhost, 127.0.0.1", 30, null);
        var renewed = await ReadThumbprintAsync(address, service.GetCertificate().Thumbprint, cancellationToken);

        Assert.NotEqual(original, renewed);
        Assert.Equal(service.GetCertificate().Thumbprint, renewed);
    }

    [Fact]
    public void GenerationPersistsTlsCertificateAndReloadsTheSameKey()
    {
        var options = CreateOptions();
        string thumbprint;
        using (var service = CreateService(options))
        {
            service.Generate("localhost, certsight.local, 127.0.0.1, ::1, büro.local, localhost", 30, null);
            var status = Assert.IsType<LocalCertificateStatus>(service.GetStatus());
            thumbprint = service.GetCertificate().Thumbprint;
            Assert.Equal(service.GetCertificate().GetCertHashString(HashAlgorithmName.SHA256), status.Thumbprint);
            Assert.Equal(["localhost", "certsight.local", "xn--bro-hoa.local", "127.0.0.1", "::1"], status.Hosts);
            Assert.InRange(status.NotAfter, DateTime.UtcNow.AddDays(29), DateTime.UtcNow.AddDays(31));
            Assert.True(service.GetCertificate().HasPrivateKey);
            Assert.True(service.GetCertificate().MatchesHostname("certsight.local"));
            Assert.True(service.GetCertificate().MatchesHostname("127.0.0.1"));
            Assert.Contains(service.GetCertificate().Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages.Cast<Oid>(),
                oid => oid.Value == "1.3.6.1.5.5.7.3.1");
            using var exported = X509CertificateLoader.LoadCertificate(service.ExportPublicCertificate());
            Assert.False(exported.HasPrivateKey);
            Assert.Equal(thumbprint, exported.Thumbprint);
            Assert.Throws<CryptographicException>(() => X509CertificateLoader.LoadPkcs12FromFile(options.CertificatePath, "wrong-password"));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(options.CertificatePath));
            }
        }

        using var reloaded = CreateService(options);
        Assert.Equal(thumbprint, reloaded.GetCertificate().Thumbprint);
        Assert.True(reloaded.GetCertificate().HasPrivateKey);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://localhost")]
    [InlineData("localhost:443")]
    [InlineData("*.example.com")]
    [InlineData("-invalid.local")]
    [InlineData("invalid_.local")]
    [InlineData("a..local")]
    public void InvalidHostsCannotReplaceTheActiveCertificate(string hosts)
    {
        var options = CreateOptions();
        using var service = CreateService(options);
        var original = File.ReadAllBytes(options.CertificatePath);
        var thumbprint = service.GetCertificate().Thumbprint;

        Assert.Throws<ArgumentException>(() => service.Generate(hosts, 30, null));

        Assert.Equal(thumbprint, service.GetCertificate().Thumbprint);
        Assert.Equal(original, File.ReadAllBytes(options.CertificatePath));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(398)]
    public void InvalidLifetimeCannotReplaceTheCertificate(int days)
    {
        using var service = CreateService(CreateOptions());
        var thumbprint = service.GetCertificate().Thumbprint;

        Assert.Throws<ArgumentOutOfRangeException>(() => service.Generate("localhost", days, null));

        Assert.Equal(thumbprint, service.GetCertificate().Thumbprint);
    }

    [Fact]
    public void RenewalKeepsThePreviousKeyUsableAndPreservesItOnStorageFailure()
    {
        var options = CreateOptions();
        using var service = CreateService(options);
        var previous = service.GetCertificate();
        service.Generate("new.local", 1, null);
        var replacement = service.GetCertificate();
        Assert.NotEqual(previous.Thumbprint, replacement.Thumbprint);
        using var oldKey = previous.GetRSAPrivateKey();
        Assert.NotNull(oldKey);
        Assert.NotEmpty(oldKey.SignData([1, 2, 3], HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var stored = File.ReadAllBytes(options.CertificatePath);
        options.CertificatePath = Path.Combine(_directory, "collision");
        Directory.CreateDirectory(options.CertificatePath);

        var exception = Record.Exception(() => service.Generate("another.local", 30, null));
        Assert.True(exception is IOException or UnauthorizedAccessException);

        Assert.Same(replacement, service.GetCertificate());
        Assert.Equal(stored, File.ReadAllBytes(Path.Combine(_directory, "server.pfx")));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void InvalidStoredCertificateIsNeverSilentlyReplaced()
    {
        var options = CreateOptions();
        using (var service = CreateService(options))
        {
            Assert.NotNull(service.GetStatus());
        }

        var original = File.ReadAllBytes(options.CertificatePath);
        options.Password = Guid.NewGuid().ToString("N");
        Assert.Throws<CryptographicException>(() => CreateService(options));
        Assert.Equal(original, File.ReadAllBytes(options.CertificatePath));

        File.WriteAllBytes(options.CertificatePath, [1, 2, 3]);
        Assert.Throws<CryptographicException>(() => CreateService(options));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(options.CertificatePath));
    }

    [Fact]
    public void DisabledServiceDoesNotCreateOrExposeKeyMaterial()
    {
        var options = CreateOptions();
        options.Enabled = false;
        using var service = CreateService(options);

        Assert.Null(service.GetStatus());
        Assert.Throws<InvalidOperationException>(() => service.Generate("localhost", 30, null));
        Assert.Throws<InvalidOperationException>(() => service.ExportPublicCertificate());
        Assert.False(Directory.Exists(_directory));
    }

    private LocalHttpsOptions CreateOptions() => new()
    {
        Enabled = true,
        CertificatePath = Path.Combine(_directory, "server.pfx"),
        Password = Guid.NewGuid().ToString("N"),
    };

    private static LocalCertificateService CreateService(LocalHttpsOptions options) =>
        new(Options.Create(options), TimeProvider.System, NullLogger<LocalCertificateService>.Instance);

    private static async Task<string> ReadThumbprintAsync(Uri address, string expectedThumbprint, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(address.Host, address.Port, cancellationToken);
        using var tls = new SslStream(client.GetStream(), leaveInnerStreamOpen: false,
            (_, certificate, _, _) => certificate?.GetCertHashString() == expectedThumbprint);
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "localhost" }, cancellationToken);
        Assert.NotNull(tls.RemoteCertificate);
        return tls.RemoteCertificate.GetCertHashString();
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
