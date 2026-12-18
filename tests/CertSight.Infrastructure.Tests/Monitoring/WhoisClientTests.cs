using System.Net;
using System.Net.Sockets;
using System.Text;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;

namespace CertSight.Infrastructure.Tests.Monitoring;

public sealed class WhoisClientTests
{
    internal const string GenericResponse = """
        Domain Name: CLIENT.XX
        Registrar: Registrar SA
        Creation Date: 2015-03-02T10:00:00Z
        Registry Expiry Date: 2027-03-02T10:00:00Z
        Domain Status: clientTransferProhibited https://icann.org/epp#clientTransferProhibited
        Domain Status: clientHold https://icann.org/epp#clientHold
        Name Server: NS1.DNS.EXAMPLE
        Name Server: ns2.dns.example.
        >>> Last update of WHOIS database: 2026-01-01T00:00:00Z <<<
        """;

    [Fact]
    public async Task FindsTheRegistryServerThroughTheReferralAndParsesItsAnswer()
    {
        await using var server = new FakeWhoisServer(query => query == "xx" ? "refer: 127.0.0.1\nwhois: 127.0.0.1\n" : GenericResponse);
        var client = server.Client(allowPrivate: true);

        var result = await client.CheckAsync("client.xx", TestContext.Current.CancellationToken);
        await client.CheckAsync("other.xx", TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(RegistrationSource.Whois, result.Source);
        Assert.Equal("Registrar SA", result.Registrar);
        Assert.Equal(new DateTimeOffset(2015, 3, 2, 10, 0, 0, TimeSpan.Zero), result.RegisteredAt);
        Assert.Equal(new DateTimeOffset(2027, 3, 2, 10, 0, 0, TimeSpan.Zero), result.ExpiresAt);
        Assert.Equal(["clientTransferProhibited", "clientHold"], result.Statuses);
        Assert.Equal(["NS1.DNS.EXAMPLE", "ns2.dns.example."], result.NameServers);
        Assert.True(result.TransferLocked);
        Assert.Equal(["xx", "client.xx", "other.xx"], server.Queries);
    }

    [Fact]
    public async Task ReportsAnExtensionWithoutWhoisServer()
    {
        await using var server = new FakeWhoisServer(_ => "% no whois server\n");

        var result = await server.Client(allowPrivate: true).CheckAsync("client.xx", TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("ni WHOIS", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefusesPrivateWhoisServers()
    {
        await using var server = new FakeWhoisServer(_ => GenericResponse);

        var result = await server.Client(allowPrivate: false).CheckAsync("client.xx", TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("privée", result.Error, StringComparison.Ordinal);
        Assert.Empty(server.Queries);
    }

    [Fact]
    public async Task ReadsABoundedResponse()
    {
        var huge = "whois: 127.0.0.1\n" + new string('x', WhoisClient.MaxResponseBytes * 2);
        await using var server = new FakeWhoisServer(_ => huge, keepOpen: true);

        var result = await server.Client(allowPrivate: true).CheckAsync("client.xx", TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("non reconnue", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void ParsesIndentedBlocksAndLeavesAmbiguousDatesUnknown()
    {
        const string nominet = """
                Domain name:
                    client.co.uk

                Registrar:
                    Registrar Ltd [Tag = REGISTRAR]
                    URL: https://registrar.example

                Relevant dates:
                    Registered on: 02-Mar-2015
                    Expiry date:  01/02/2027

                Registration status:
                    Registered until expiry date.

                Name servers:
                    ns1.dns.example        192.0.2.1
                    ns2.dns.example        2001:db8::1
            """;

        var result = WhoisParser.Parse(nominet, "client.co.uk", "whois.nic.uk");

        Assert.True(result.Succeeded);
        Assert.Equal("Registrar Ltd [Tag = REGISTRAR]", result.Registrar);
        Assert.Equal(new DateTimeOffset(2015, 3, 2, 0, 0, 0, TimeSpan.Zero), result.RegisteredAt);
        Assert.Null(result.ExpiresAt);
        Assert.Equal(["ns1.dns.example", "ns2.dns.example"], result.NameServers);
        Assert.Null(result.TransferLocked);
    }

    [Theory]
    [InlineData("No match for \"CLIENT.XX\".")]
    [InlineData("%% NOT FOUND")]
    [InlineData("Domain not found.")]
    public void ReportsUnknownDomains(string text)
    {
        var result = WhoisParser.Parse(text, "client.xx", "whois.nic.xx");

        Assert.False(result.Succeeded);
        Assert.Contains("ne connaît pas", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("whois: Whois.NIC.example", "whois.nic.example")]
    [InlineData("whois: 127.0.0.1:4343", null)]
    [InlineData("whois: whois.nic.example:43", null)]
    [InlineData("whois: http://whois.nic.example/", null)]
    [InlineData("whois: whois.nic.example/path", null)]
    public void AcceptsOnlyBareHostReferralsSoThePortStaysFixed(string text, string? expected) =>
        Assert.Equal(expected, WhoisParser.ReferralServer(text));

    [Theory]
    [InlineData("2027.03.02", "2027-03-02")]
    [InlineData("2027-03-02 10:00:00 UTC", "2027-03-02T10:00:00")]
    [InlineData("20270302", "2027-03-02")]
    [InlineData("02.03.2027", "2027-03-02")]
    [InlineData("03/02/2027", null)]
    [InlineData("soon", null)]
    public void ParsesOnlyUnambiguousDates(string value, string? expected) =>
        Assert.Equal(expected is null ? null : DateTimeOffset.Parse(expected + "Z", System.Globalization.CultureInfo.InvariantCulture), WhoisParser.Date(value));
}

/// <summary>Answers each WHOIS query (one line) on a loopback port, then closes the connection unless asked to keep it open.</summary>
internal sealed class FakeWhoisServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    public FakeWhoisServer(Func<string, string> respond, bool keepOpen = false)
    {
        _listener.Start();
        _loop = Task.Run(async () =>
        {
            var connections = new List<Task>();
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    var connection = await _listener.AcceptTcpClientAsync(_stop.Token);
                    connections.Add(AnswerAsync(connection, respond, keepOpen));
                }
            }
            finally
            {
                await Task.WhenAll(connections).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        });
    }

    public List<string> Queries { get; } = [];

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public WhoisClient Client(bool allowPrivate) =>
        new(new ServerNetworkPolicy(_ => Task.FromResult(allowPrivate)), TimeSpan.FromSeconds(5), "127.0.0.1", Port, TimeProvider.System);

    private async Task AnswerAsync(TcpClient connection, Func<string, string> respond, bool keepOpen)
    {
        using (connection)
        {
            await using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var query = await reader.ReadLineAsync(_stop.Token) ?? "";
            lock (Queries)
            {
                Queries.Add(query);
            }

            await stream.WriteAsync(Encoding.UTF8.GetBytes(respond(query)), _stop.Token);
            if (keepOpen)
            {
                await Task.Delay(Timeout.Infinite, _stop.Token);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _loop;
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }

        _stop.Dispose();
    }
}
