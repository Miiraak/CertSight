using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace CertSight.Web.Tests.Security;

public sealed class ForwardedHeadersTests
{
    [Fact]
    public async Task HttpsSchemeIsAcceptedOnlyFromConfiguredProxy()
    {
        var trustedStatus = await GetStatusFromProxyAsync(IPAddress.Parse("203.0.113.10"));
        var untrustedStatus = await GetStatusFromProxyAsync(IPAddress.Parse("203.0.113.11"));

        Assert.Equal(HttpStatusCode.NoContent, trustedStatus);
        Assert.Equal(HttpStatusCode.TemporaryRedirect, untrustedStatus);
    }

    private static async Task<HttpStatusCode> GetStatusFromProxyAsync(IPAddress remoteAddress)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:CertSight", "Host=localhost;Database=certsight_unused");
            builder.UseSetting("ForwardedHeaders:KnownProxies:0", "203.0.113.10");
            builder.ConfigureTestServices(services =>
            {
                services.Configure<HttpsRedirectionOptions>(options => options.HttpsPort = 443);
                services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(remoteAddress));
            });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/healthz");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        return response.StatusCode;
    }

    private sealed class RemoteAddressStartupFilter(IPAddress remoteAddress) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            application =>
            {
                application.Use(async (context, nextRequest) =>
                {
                    context.Connection.RemoteIpAddress = remoteAddress;
                    await nextRequest();
                });
                next(application);
            };
    }
}
