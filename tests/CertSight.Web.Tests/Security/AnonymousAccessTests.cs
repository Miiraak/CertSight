using System.Net;

namespace CertSight.Web.Tests.Security;

public sealed class AnonymousAccessTests
{
    [Fact]
    public async Task ProtectedPageRedirectsToLogin()
    {
        await using var factory = new CertSightWebApplicationFactory(CertSightWebApplicationFactory.UnusedConnectionString);
        using var client = factory.CreateHttpsClient();

        using var response = await client.GetAsync("/", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Account/Login", FormClient.RedirectPath(response));
    }

    [Theory]
    [InlineData("/Account/Login")]
    [InlineData("/Account/AccessDenied")]
    [InlineData("/Account/Lockout")]
    [InlineData("/app.css")]
    public async Task PublicResourceIsServedToAnonymousUser(string path)
    {
        // Registration disabled: whether the registration link shows would otherwise need the database.
        await using var factory = new CertSightWebApplicationFactory(
            CertSightWebApplicationFactory.UnusedConnectionString, registrationEnabled: false);
        using var client = factory.CreateHttpsClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task RegistrationIsNotFoundWhenDisabled()
    {
        await using var factory = new CertSightWebApplicationFactory(
            CertSightWebApplicationFactory.UnusedConnectionString, registrationEnabled: false);
        using var client = factory.CreateHttpsClient();

        using var response = await client.GetAsync("/Account/Register", TestContext.Current.CancellationToken);
        var login = await client.GetStringAsync("/Account/Login", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("Account/Register", login, StringComparison.Ordinal);
    }
}
