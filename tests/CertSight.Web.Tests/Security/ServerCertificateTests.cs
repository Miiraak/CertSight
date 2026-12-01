using System.Net;
using System.Security.Cryptography.X509Certificates;
using CertSight.Infrastructure.Tests;
using CertSight.Web.Security;
using Microsoft.Extensions.DependencyInjection;

namespace CertSight.Web.Tests.Security;

[Trait("Category", "Integration")]
public sealed class ServerCertificateTests
{
    [Fact]
    public async Task OwnerCanRenewAndDownloadOnlyThePublicCertificate()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = Path.Combine(Path.GetTempPath(), $"certsight-https-ui-{Guid.NewGuid():N}");
        try
        {
            await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
            await using var factory = new CertSightWebApplicationFactory(database.ConnectionString, configureTestServices: services =>
                services.Configure<LocalHttpsOptions>(options =>
                {
                    options.Enabled = true;
                    options.CertificatePath = Path.Combine(directory, "server.pfx");
                    options.Password = Guid.NewGuid().ToString("N");
                }));
            using var owner = factory.CreateHttpsClient();
            using var otherMsp = factory.CreateHttpsClient();
            using var anonymous = factory.CreateHttpsClient();
            (await FormClient.RegisterAsync(owner, "Owner", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();
            (await FormClient.RegisterAsync(otherMsp, "Other", "admin@other.ch", TestUsers.Password, cancellationToken)).Dispose();
            var service = factory.Services.GetRequiredService<LocalCertificateService>();
            var original = service.GetCertificate().Thumbprint;
            const string path = "/admin/server/certificate";

            using var noConfirmation = await FormClient.SubmitAsync(owner, path, "generate-certificate",
                [new("Input.Hosts", "localhost"), new("Input.ValidityDays", "30")], cancellationToken);
            Assert.Equal(HttpStatusCode.OK, noConfirmation.StatusCode);
            Assert.Contains("Confirmez le remplacement", WebUtility.HtmlDecode(await noConfirmation.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
            Assert.Equal(original, service.GetCertificate().Thumbprint);

            using var invalid = await FormClient.SubmitAsync(owner, path, "generate-certificate",
                [new("Input.Hosts", "https://invalid"), new("Input.ValidityDays", "30"), new("Input.ConfirmReplacement", "true")], cancellationToken);
            Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
            Assert.Contains("sans URL", WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
            Assert.Equal(original, service.GetCertificate().Thumbprint);

            using var forbiddenPost = await FormClient.SubmitAsync(otherMsp, path, "generate-certificate",
                [new("Input.Hosts", "other.local"), new("Input.ValidityDays", "30"), new("Input.ConfirmReplacement", "true")],
                cancellationToken, tokenPath: "/settings");
            Assert.Equal("/Account/AccessDenied", FormClient.RedirectPath(forbiddenPost));
            Assert.Equal(original, service.GetCertificate().Thumbprint);
            using var noToken = await owner.PostAsync(path, new FormUrlEncodedContent(
                [new("_handler", "generate-certificate"), new("Input.Hosts", "localhost"), new("Input.ValidityDays", "30"),
                    new("Input.ConfirmReplacement", "true")]), cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);

            using var generated = await FormClient.SubmitAsync(owner, path, "generate-certificate",
                [new("Input.Hosts", "localhost, certsight.local, 127.0.0.1"), new("Input.ValidityDays", "30"),
                    new("Input.ConfirmReplacement", "true")], cancellationToken);
            Assert.Equal(path, FormClient.RedirectPath(generated));
            Assert.NotEqual(original, service.GetCertificate().Thumbprint);
            using var download = await owner.GetAsync($"{path}/download", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal("no-store", download.Headers.CacheControl?.ToString());
            using var certificate = X509CertificateLoader.LoadCertificate(await download.Content.ReadAsByteArrayAsync(cancellationToken));
            Assert.False(certificate.HasPrivateKey);
            Assert.Equal(service.GetCertificate().Thumbprint, certificate.Thumbprint);
            using var forbiddenDownload = await otherMsp.GetAsync($"{path}/download", cancellationToken);
            using var forbiddenPage = await otherMsp.GetAsync(path, cancellationToken);
            using var anonymousDownload = await anonymous.GetAsync($"{path}/download", cancellationToken);
            Assert.Equal("/Account/AccessDenied", FormClient.RedirectPath(forbiddenDownload));
            Assert.Equal("/Account/AccessDenied", FormClient.RedirectPath(forbiddenPage));
            Assert.Equal("/Account/Login", FormClient.RedirectPath(anonymousDownload));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ExistingDeploymentsKeepTheirExternalCertificateConfiguration()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var owner = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(owner, "Owner", "owner@owner.ch", TestUsers.Password, cancellationToken)).Dispose();

        var page = await owner.GetStringAsync("/admin/server/certificate", cancellationToken);
        using var download = await owner.GetAsync("/admin/server/certificate/download", cancellationToken);

        Assert.Contains("LocalHttps:Enabled", page, StringComparison.Ordinal);
        Assert.DoesNotContain("generate-certificate", page, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
    }
}
