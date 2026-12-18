using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests.Monitoring;

public sealed class SslAnalysisCheckerTests
{
    private static readonly SslCertificateChecker _allowingPrivate =
        new(Options.Create(new MonitoringOptions()), new ServerNetworkPolicy(_ => Task.FromResult(true)));

    [Fact]
    public async Task RecordsChainNegotiationKeySignatureAndScts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var chain = TestChain.Create("localhost", withScts: true);
        using var listener = Listen(IPAddress.Loopback);
        var server = ServeTlsAsync(listener, chain, 1, startTls: false, cancellationToken);

        var result = await _allowingPrivate.CheckAsync("localhost", Port(listener), SslCheckOptions.Default, cancellationToken);
        await server;

        Assert.True(result.Succeeded, result.Error);
        Assert.StartsWith("TLS 1.", result.TlsProtocol, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(result.CipherSuite));
        Assert.Equal(("ECDSA", 256), (result.KeyAlgorithm, result.KeySize));
        Assert.Equal("sha256ECDSA", result.SignatureAlgorithm);
        Assert.Equal(2, result.SctCount);
        Assert.False(result.SelfSigned);
        Assert.False(result.ChainValid);
        Assert.Equal("CN=Test Intermediate, O=CertSight Test", result.Chain[0].Subject);
        Assert.Equal(chain.Intermediate.NotAfter.ToUniversalTime(), result.Chain[0].NotAfter.UtcDateTime);
        Assert.Null(result.LegacyProtocols);
        Assert.Empty(result.Endpoints);
    }

    [Fact]
    public async Task UpgradesSmtpWithStartTlsAndProbesLegacyProtocolsThroughTheSameDialogue()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var chain = TestChain.Create("localhost", withScts: false);
        using var listener = Listen(IPAddress.Loopback);
        var server = ServeTlsAsync(listener, chain, 3, startTls: true, cancellationToken);

        var result = await _allowingPrivate.CheckAsync(
            "localhost", Port(listener), new(TlsMode.SmtpStartTls, AnalysisOptions.SslLegacyProtocols), cancellationToken);
        var commands = await server;

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(0, result.SctCount);
        Assert.Equal([], result.LegacyProtocols);
        Assert.Equal(3, commands.Count(c => c == "STARTTLS"));
    }

    [Fact]
    public async Task SilentLegacyProbeKeepsTheCertificateAndLeavesProtocolsUntested()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var chain = TestChain.Create("localhost", withScts: false);
        using var listener = Listen(IPAddress.Loopback);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var server = Task.Run(async () =>
        {
            await ServeTlsAsync(listener, chain, 1, startTls: false, stop.Token);

            // The probe connection is accepted but never answered.
            using var silent = await listener.AcceptTcpClientAsync(stop.Token);
            await Task.Delay(Timeout.Infinite, stop.Token);
        }, cancellationToken);
        var checker = new SslCertificateChecker(
            Options.Create(new MonitoringOptions { CheckTimeout = TimeSpan.FromSeconds(2) }), new ServerNetworkPolicy(_ => Task.FromResult(true)));

        var result = await checker.CheckAsync("localhost", Port(listener), new(TlsMode.Direct, AnalysisOptions.SslLegacyProtocols), cancellationToken);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => server);

        Assert.True(result.Succeeded, result.Error);
        Assert.Null(result.LegacyProtocols);
    }

    [Fact]
    public async Task SmtpServerWithoutStartTlsIsReported()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var listener = Listen(IPAddress.Loopback);
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync(cancellationToken);
            var stream = client.GetStream();
            await WriteAsync(stream, "220 mail.example ESMTP");
            await ReadLineAsync(stream, cancellationToken);
            await WriteAsync(stream, "250-mail.example\r\n250 SIZE 1000");
            await ReadLineAsync(stream, cancellationToken);
        }, cancellationToken);

        var result = await _allowingPrivate.CheckAsync("localhost", Port(listener), new(TlsMode.SmtpStartTls), cancellationToken);
        await server;

        Assert.False(result.Succeeded);
        Assert.Contains("STARTTLS", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LegacyProbeReadsOnlyTheServerHelloVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var listener = Listen(IPAddress.Loopback);
        var hellos = new List<byte[]>();
        var server = Task.Run(async () =>
        {
            for (var i = 0; i < 2; i++)
            {
                using var client = await listener.AcceptTcpClientAsync(cancellationToken);
                var stream = client.GetStream();
                var header = new byte[5];
                await stream.ReadExactlyAsync(header, cancellationToken);
                var body = new byte[header[3] << 8 | header[4]];
                await stream.ReadExactlyAsync(body, cancellationToken);
                hellos.Add([.. header, .. body]);

                // Accepts TLS 1.0 only: TLS 1.1 is refused with a protocol_version alert.
                byte[] reply = body[5] == 1 ? [0x16, 0x03, 0x01, 0x00, 0x06, 0x02, 0x00, 0x00, 0x02, 0x03, 0x01] : [0x15, 0x03, 0x01, 0x00, 0x02, 0x02, 0x46];
                await stream.WriteAsync(reply, cancellationToken);
            }
        }, cancellationToken);

        var accepted = await LegacyTlsProbe.AcceptedProtocolsAsync("www.client.ch", IPAddress.Loopback, Port(listener), TlsMode.Direct, cancellationToken);
        await server;

        Assert.Equal(["TLS 1.0"], accepted);
        Assert.All(hellos, hello => Assert.Equal([0x16, 0x03, 0x01], hello[..3]));
        Assert.Equal([1, 2], hellos.Select(hello => (int)hello[10]));
        Assert.All(hellos, hello => Assert.Contains("www.client.ch", Encoding.ASCII.GetString(hello), StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChecksEveryAddressWhenEnabled()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var chain = TestChain.Create("localhost", withScts: false);
        using var listener = new TcpListener(IPAddress.IPv6Any, 0);
        listener.Server.DualMode = true;
        listener.Start();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var server = ServeTlsAsync(listener, chain, int.MaxValue, startTls: false, stop.Token);

        var result = await _allowingPrivate.CheckAsync(
            "localhost", Port(listener), new(TlsMode.Direct, AnalysisOptions.SslAllAddresses), cancellationToken);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => server);

        Assert.True(result.Succeeded, result.Error);
        var ipv4 = Assert.Single(result.Endpoints, e => e.Address == "127.0.0.1");
        Assert.Equal(result.Thumbprint, ipv4.Thumbprint);
        Assert.Equal(
            (await Dns.GetHostAddressesAsync("localhost", cancellationToken)).Distinct().Count(),
            result.Endpoints.Count);
    }

    [Fact]
    public async Task OptionalConnectionsAreRefusedForPrivateAddressesByDefault()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var listener = Listen(IPAddress.Loopback);
        var checker = new SslCertificateChecker(Options.Create(new MonitoringOptions()), new ServerNetworkPolicy(_ => Task.FromResult(false)));

        var result = await checker.CheckAsync("localhost", Port(listener), new(TlsMode.SmtpStartTls, AnalysisOptions.All), cancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("adresse privée", result.Error, StringComparison.Ordinal);
        Assert.False(listener.Pending());
    }

    [Fact]
    public void MalformedSctListCountsNothing()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=sct", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509Extension("1.3.6.1.4.1.11129.2.4.2", [0x04, 0x04, 0x00, 0x09, 0x00, 0x01], false));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        Assert.Equal(0, SslCertificateChecker.CountScts(certificate));
    }

    private static TcpListener Listen(IPAddress address)
    {
        var listener = new TcpListener(address, 0);
        listener.Start();
        return listener;
    }

    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    /// <returns>The SMTP commands received.</returns>
    private static async Task<List<string>> ServeTlsAsync(
        TcpListener listener, TestChain chain, int connections, bool startTls, CancellationToken cancellationToken)
    {
        var commands = new List<string>();
        var context = SslStreamCertificateContext.Create(chain.Leaf, [chain.Intermediate], offline: true);
        for (var i = 0; i < connections; i++)
        {
            using var client = await listener.AcceptTcpClientAsync(cancellationToken);
            var stream = client.GetStream();
            if (startTls)
            {
                await WriteAsync(stream, "220 mail.example ESMTP");
                commands.Add(await ReadLineAsync(stream, cancellationToken));
                await WriteAsync(stream, "250-mail.example\r\n250-SIZE 1000\r\n250 STARTTLS");
                commands.Add(await ReadLineAsync(stream, cancellationToken));
                await WriteAsync(stream, "220 Ready to start TLS");
            }

            try
            {
                using var ssl = new SslStream(stream, leaveInnerStreamOpen: true);
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificateContext = context }, cancellationToken);
            }
            catch (Exception ex) when (ex is AuthenticationException or IOException)
            {
                // Legacy protocol probes are refused by the server.
            }
        }

        return commands;
    }

    private static async Task WriteAsync(Stream stream, string reply) => await stream.WriteAsync(Encoding.ASCII.GetBytes(reply + "\r\n"));

    private static async Task<string> ReadLineAsync(Stream stream, CancellationToken cancellationToken)
    {
        var line = new StringBuilder();
        var buffer = new byte[1];
        while (await stream.ReadAsync(buffer, cancellationToken) == 1 && buffer[0] != '\n')
        {
            line.Append((char)buffer[0]);
        }

        return line.ToString().TrimEnd('\r');
    }

    /// <summary>Root, intermediate and ECDSA leaf certificates; the root is not trusted by the machine.</summary>
    private sealed class TestChain : IDisposable
    {
        private TestChain(X509Certificate2 root, X509Certificate2 intermediate, X509Certificate2 leaf)
        {
            Root = root;
            Intermediate = intermediate;
            Leaf = leaf;
        }

        public X509Certificate2 Root { get; }

        public X509Certificate2 Intermediate { get; }

        public X509Certificate2 Leaf { get; }

        public static TestChain Create(string name, bool withScts)
        {
            var now = DateTimeOffset.UtcNow;
            using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var rootRequest = new CertificateRequest("CN=Test Root, O=CertSight Test", rootKey, HashAlgorithmName.SHA256);
            rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            var root = rootRequest.CreateSelfSigned(now.AddDays(-2), now.AddYears(5));

            using var intermediateKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var intermediateRequest = new CertificateRequest("CN=Test Intermediate, O=CertSight Test", intermediateKey, HashAlgorithmName.SHA256);
            intermediateRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            using var intermediatePublic = intermediateRequest.Create(root, now.AddDays(-1), now.AddYears(2), [1, 2, 3, 4]);
            var intermediate = intermediatePublic.CopyWithPrivateKey(intermediateKey);

            using var leafKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var leafRequest = new CertificateRequest($"CN={name}", leafKey, HashAlgorithmName.SHA256);
            var sans = new SubjectAlternativeNameBuilder();
            sans.AddDnsName(name);
            leafRequest.CertificateExtensions.Add(sans.Build());
            if (withScts)
            {
                // OCTET STRING holding a 10-byte list of two 3-byte SCTs.
                leafRequest.CertificateExtensions.Add(new X509Extension(
                    "1.3.6.1.4.1.11129.2.4.2", [0x04, 0x0C, 0x00, 0x0A, 0x00, 0x03, 0xAA, 0xBB, 0xCC, 0x00, 0x03, 0xDD, 0xEE, 0xFF], false));
            }

            using var leafPublic = leafRequest.Create(intermediate, now.AddDays(-1), now.AddDays(90), [5, 6, 7, 8]);
            using var leafWithKey = leafPublic.CopyWithPrivateKey(leafKey);
            var leaf = X509CertificateLoader.LoadPkcs12(leafWithKey.Export(X509ContentType.Pfx), null);
            return new TestChain(root, intermediate, leaf);
        }

        public void Dispose()
        {
            Root.Dispose();
            Intermediate.Dispose();
            Leaf.Dispose();
        }
    }
}
