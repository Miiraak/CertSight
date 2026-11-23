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

    private static async Task<CertSight.Core.Monitoring.DomainRegistrationResult> CheckAsync(HttpStatusCode status, string body)
    {
        using var client = new HttpClient(new StubHandler(status, body));
        return await new RdapChecker(client, Options.Create(new MonitoringOptions()))
            .CheckAsync("client.ch", TestContext.Current.CancellationToken);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
