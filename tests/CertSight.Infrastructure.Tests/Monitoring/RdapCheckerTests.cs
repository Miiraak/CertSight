using System.Net;
using System.Net.Sockets;
using System.Text;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Monitoring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests.Monitoring;

public sealed class RdapCheckerTests
{
    private const string Response = """
        {
          "status": ["client transfer prohibited"],
          "events": [
            { "eventAction": "registration", "eventDate": "2015-03-02T10:00:00Z" },
            { "eventAction": "expiration", "eventDate": "2027-03-02T10:00:00Z" }
          ],
          "entities": [
            { "roles": ["registrant"], "vcardArray": ["vcard", [["fn", {}, "text", "Someone"]]] },
            { "roles": ["registrar"], "vcardArray": ["vcard", [["version", {}, "text", "4.0"], ["fn", {}, "text", "Registrar SA"]]] }
          ]
        }
        """;

    [Fact]
    public async Task ParsesRegistrarDatesAndStatuses()
    {
        var result = await CheckAsync(HttpStatusCode.OK, Response);

        Assert.True(result.Succeeded);
        Assert.Equal("Registrar SA", result.Registrar);
        Assert.Equal(new DateTimeOffset(2027, 3, 2, 10, 0, 0, TimeSpan.Zero), result.ExpiresAt);
        Assert.Equal(["client transfer prohibited"], result.Statuses);
    }

    [Fact]
    public async Task MissingExpirationStaysNullInsteadOfBeingEstimated()
    {
        var result = await CheckAsync(HttpStatusCode.OK, """{ "events": [ { "eventAction": "registration", "eventDate": "2015-03-02T10:00:00Z" } ] }""");

        Assert.True(result.Succeeded);
        Assert.Null(result.ExpiresAt);
        Assert.Null(result.Registrar);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "RDAP")]
    [InlineData(HttpStatusCode.TooManyRequests, "Limite")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task ReportsRdapErrorsAsFailures(HttpStatusCode status, string message)
    {
        var result = await CheckAsync(status, "");

        Assert.False(result.Succeeded);
        Assert.Contains(message, result.Error, StringComparison.Ordinal);
    }

    private const string Bootstrap = """
        { "services": [ [["ch", "li"], ["http://insecure.example/", "https://rdap.nic.ch/"]], [["com"], ["https://rdap.verisign.com/com/v1/"]] ] }
        """;

    [Fact]
    public async Task QueriesTheRegistryListedInTheBootstrapFile()
    {
        var requests = new List<string>();
        using var client = new HttpClient(new RoutingHandler(request =>
        {
            requests.Add(request.RequestUri!.ToString());
            return request.RequestUri.Host == "data.iana.org" ? Json(Bootstrap) : Json(Response);
        }));
        using var checker = new RdapChecker(client, Options.Create(new MonitoringOptions()), TimeProvider.System);

        var result = await checker.CheckAsync("client.ch", AnalysisOptions.None, TestContext.Current.CancellationToken);
        await checker.CheckAsync("other.ch", AnalysisOptions.None, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(
            ["https://data.iana.org/rdap/dns.json", "https://rdap.nic.ch/domain/client.ch", "https://rdap.nic.ch/domain/other.ch"], requests);
    }

    [Theory]
    [InlineData("""["rdap_level_0", "icann_rdap_response_profile_0"]""", false)]
    [InlineData("""["rdap_level_0"]""", null)]
    public async Task ReadsNameServersAndTheTransferLockOfEppRegistries(string conformance, bool? locked)
    {
        var result = await CheckAsync(HttpStatusCode.OK, $$"""
            {
              "rdapConformance": {{conformance}},
              "status": ["active"],
              "nameservers": [ { "ldhName": "ns1.dns.example" }, { "ldhName": "NS2.DNS.EXAMPLE" }, "bad" ]
            }
            """);

        Assert.True(result.Succeeded);
        Assert.Equal(["ns1.dns.example", "NS2.DNS.EXAMPLE"], result.NameServers);
        Assert.Equal(locked, result.TransferLocked);
    }

    [Fact]
    public async Task UsesWhoisForAnExtensionWithoutRdapOnlyWhenEnabled()
    {
        await using var whois = new FakeWhoisServer(query => query == "xx" ? "whois: 127.0.0.1\n" : WhoisClientTests.GenericResponse);
        var requests = new List<string>();
        using var client = new HttpClient(new RoutingHandler(request =>
        {
            requests.Add(request.RequestUri!.Host);
            return request.RequestUri.Host == "data.iana.org" ? Json(Bootstrap) : new HttpResponseMessage(HttpStatusCode.NotFound);
        }));
        using var checker = new RdapChecker(client, Options.Create(new MonitoringOptions()), TimeProvider.System, whois.Client(allowPrivate: true));
        var cancellationToken = TestContext.Current.CancellationToken;

        var withoutWhois = await checker.CheckAsync("client.xx", AnalysisOptions.None, cancellationToken);
        var withWhois = await checker.CheckAsync("client.xx", AnalysisOptions.RegistrationWhois, cancellationToken);
        var registryDomain = await checker.CheckAsync("client.ch", AnalysisOptions.RegistrationWhois, cancellationToken);

        Assert.False(withoutWhois.Succeeded);
        Assert.True(withWhois.Succeeded, withWhois.Error);
        Assert.Equal(RegistrationSource.Whois, withWhois.Source);
        Assert.False(registryDomain.Succeeded);
        Assert.Equal(["data.iana.org", "rdap.org", "rdap.nic.ch"], requests);
        Assert.Equal(["xx", "client.xx"], whois.Queries);
    }

    [Fact]
    public async Task FallsBackToTheConfiguredServerWhenTheRegistryIsDown()
    {
        using var client = new HttpClient(new RoutingHandler(request => request.RequestUri!.Host switch
        {
            "data.iana.org" => Json(Bootstrap),
            "rdap.nic.ch" => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            _ => Json(Response),
        }));
        using var checker = new RdapChecker(client, Options.Create(new MonitoringOptions()), TimeProvider.System);

        var result = await checker.CheckAsync("client.ch", AnalysisOptions.None, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal("Registrar SA", result.Registrar);
    }

    [Fact]
    public async Task ReportsTheServerThatCouldNotBeReached()
    {
        using var client = new HttpClient(new RoutingHandler(_ => throw new HttpRequestException("no route")));
        using var checker = new RdapChecker(client, Options.Create(new MonitoringOptions()), TimeProvider.System);

        var result = await checker.CheckAsync("client.ch", AnalysisOptions.None, TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("rdap.org", result.Error, StringComparison.Ordinal);
        Assert.Contains("no route", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RdapHandlerRejectsPrivateDestinationsWithoutUsingAProxy()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var handler = DependencyInjection.CreateRdapHandler(new ServerNetworkPolicy(_ => Task.FromResult(false)));
        using var client = new HttpClient(handler);

        Assert.False(handler.UseProxy);
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.GetAsync($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/", TestContext.Current.CancellationToken));
        Assert.False(listener.Pending());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RdapHandlerRechecksNetworkPolicyBeforeReusingAConnection()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:CertSight"] = database.ConnectionString,
        }).Build();
        await using var services = new ServiceCollection().AddLogging().AddCertSightDatabase(configuration).BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<ServerSettingsService>();
        await settings.SetAllowPrivateAddressesAsync(true, null, cancellationToken);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var handler = DependencyInjection.CreateRdapHandler(services.GetRequiredService<ServerNetworkPolicy>());
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var networkCancellation = deadline.Token;
        var url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var firstRequest = client.GetAsync(url, networkCancellation);
        using var connection = await listener.AcceptTcpClientAsync(networkCancellation);
        await using var stream = connection.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        while (!string.IsNullOrEmpty(await reader.ReadLineAsync(networkCancellation)))
        {
        }

        await stream.WriteAsync(
            Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: keep-alive\r\n\r\nOK"), networkCancellation);
        using (var response = await firstRequest)
        {
            Assert.Equal("OK", await response.Content.ReadAsStringAsync(networkCancellation));
        }

        await settings.SetAllowPrivateAddressesAsync(false, null, cancellationToken);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(url, networkCancellation));
        Assert.False(listener.Pending());
    }

    [Fact]
    public async Task RdapHandlerValidatesEachRedirectDestination()
    {
        using var origin = new TcpListener(IPAddress.Loopback, 0);
        using var target = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        target.Start();
        var allowPrivate = true;
        using var handler = DependencyInjection.CreateRdapHandler(new ServerNetworkPolicy(_ => Task.FromResult(allowPrivate)));
        using var client = new HttpClient(handler);
        var cancellationToken = TestContext.Current.CancellationToken;
        var originPort = ((IPEndPoint)origin.LocalEndpoint).Port;
        var targetPort = ((IPEndPoint)target.LocalEndpoint).Port;

        var serve = RedirectAsync();
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync($"http://127.0.0.1:{originPort}/", cancellationToken));
        await serve;
        Assert.False(target.Pending());

        async Task RedirectAsync()
        {
            using var connection = await origin.AcceptTcpClientAsync(cancellationToken);
            await using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(cancellationToken)))
            {
            }

            allowPrivate = false;
            var response = $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{targetPort}/\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(response), cancellationToken);
        }
    }

    [Fact]
    public async Task RdapHandlerFollowsAtMostThreeRedirects()
    {
        using var origin = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        using var handler = DependencyInjection.CreateRdapHandler(new ServerNetworkPolicy(_ => Task.FromResult(true)));
        using var client = new HttpClient(handler);
        var cancellationToken = TestContext.Current.CancellationToken;
        var port = ((IPEndPoint)origin.LocalEndpoint).Port;
        var requests = 0;
        var serve = ServeAsync();

        using var response = await client.GetAsync($"http://127.0.0.1:{port}/", cancellationToken);
        await serve;
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(4, requests);

        async Task ServeAsync()
        {
            for (var i = 0; i < 4; i++)
            {
                using var connection = await origin.AcceptTcpClientAsync(cancellationToken);
                await using var stream = connection.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync(cancellationToken)))
                {
                }

                requests++;
                var redirect = $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{port}/{requests}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(redirect), cancellationToken);
            }
        }
    }

    [Theory]
    [InlineData("Monitoring:RdapBootstrapUrl", "http://example.com/")]
    [InlineData("Monitoring:RdapBaseUrl", "https://user:password@example.com/")]
    public void RejectsInsecureRdapConfiguration(string key, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();
        using var services = new ServiceCollection().AddCertSightMonitoring(configuration).BuildServiceProvider();
        var error = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<MonitoringOptions>>().Value);
        Assert.Contains("URL HTTPS", error.Message, StringComparison.Ordinal);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static async Task<CertSight.Core.Monitoring.DomainRegistrationResult> CheckAsync(HttpStatusCode status, string body)
    {
        using var client = new HttpClient(new StubHandler(status, body));
        using var checker = new RdapChecker(client, Options.Create(new MonitoringOptions()), TimeProvider.System);
        return await checker.CheckAsync("client.ch", AnalysisOptions.None, TestContext.Current.CancellationToken);
    }

    private sealed class RoutingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
