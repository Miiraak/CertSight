using System.Net;
using CertSight.Infrastructure.Monitoring;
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
        using var checker = new RdapChecker(client, Options.Create(new MonitoringOptions()));

        var result = await checker.CheckAsync("client.ch", TestContext.Current.CancellationToken);
        await checker.CheckAsync("other.ch", TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(
            ["https://data.iana.org/rdap/dns.json", "https://rdap.nic.ch/domain/client.ch", "https://rdap.nic.ch/domain/other.ch"], requests);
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
        using var checker = new RdapChecker(client, Options.Create(new MonitoringOptions()));

        var result = await checker.CheckAsync("client.ch", TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal("Registrar SA", result.Registrar);
    }

    [Fact]
    public async Task ReportsTheServerThatCouldNotBeReached()
    {
        using var client = new HttpClient(new RoutingHandler(_ => throw new HttpRequestException("no route")));
        using var checker = new RdapChecker(client, Options.Create(new MonitoringOptions()));

        var result = await checker.CheckAsync("client.ch", TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("rdap.org", result.Error, StringComparison.Ordinal);
        Assert.Contains("no route", result.Error, StringComparison.Ordinal);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static async Task<CertSight.Core.Monitoring.DomainRegistrationResult> CheckAsync(HttpStatusCode status, string body)
    {
        using var client = new HttpClient(new StubHandler(status, body));
        using var checker = new RdapChecker(client, Options.Create(new MonitoringOptions()));
        return await checker.CheckAsync("client.ch", TestContext.Current.CancellationToken);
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
