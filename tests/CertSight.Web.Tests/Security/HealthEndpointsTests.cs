using System.Net;
using CertSight.Infrastructure.Tests;

namespace CertSight.Web.Tests.Security;

[Trait("Category", "Integration")]
public sealed class HealthEndpointsTests
{
    [Fact]
    public async Task HealthAndReadinessAreAnonymousAndExposeNoDetails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateHttpsClient();

        using var health = await client.GetAsync("/healthz", cancellationToken);
        using var readiness = await client.GetAsync("/healthz/ready", cancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, health.StatusCode);
        Assert.Empty(await health.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(HttpStatusCode.NoContent, readiness.StatusCode);
        Assert.Empty(await readiness.Content.ReadAsByteArrayAsync(cancellationToken));
    }
}
