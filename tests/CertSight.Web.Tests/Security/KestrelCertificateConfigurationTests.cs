using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CertSight.Web.Tests.Security;

public sealed class KestrelCertificateConfigurationTests
{
    [Fact]
    public async Task LegacyCertificateManagementSettingsAreIgnored()
    {
        using var factory = CreateFactory(builder =>
        {
            builder.UseSetting("Local" + "Https:Enabled", "true");
            builder.UseSetting("Local" + "Https:CertificatePath", "/missing/certificate.pfx");
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/healthz", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public void MissingPemCertificateFailsAtStartupWithFrenchError()
    {
        var directory = Directory.CreateTempSubdirectory("certsight-tls-");
        try
        {
            using var factory = CreateFactory(builder =>
            {
                builder.UseSetting("Kestrel:Certificates:Default:Path", Path.Combine(directory.FullName, "missing-cert.pem"));
                builder.UseSetting("Kestrel:Certificates:Default:KeyPath", Path.Combine(directory.FullName, "missing-key.pem"));
            });

            var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

            Assert.Contains("Impossible de charger le certificat HTTPS monté", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void MismatchedPemCertificateAndKeyFailAtStartupWithFrenchError()
    {
        var directory = Directory.CreateTempSubdirectory("certsight-tls-");
        try
        {
            var certificatePath = Path.Combine(directory.FullName, "certificate.pem");
            var keyPath = Path.Combine(directory.FullName, "key.pem");
            using var certificateKey = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", certificateKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
            File.WriteAllText(certificatePath, certificate.ExportCertificatePem());

            using var mismatchedKey = RSA.Create(2048);
            File.WriteAllText(keyPath, mismatchedKey.ExportPkcs8PrivateKeyPem());

            using var factory = CreateFactory(builder =>
            {
                builder.UseSetting("Kestrel:Certificates:Default:Path", certificatePath);
                builder.UseSetting("Kestrel:Certificates:Default:KeyPath", keyPath);
            });

            var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

            Assert.Contains("Impossible de charger le certificat HTTPS monté", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(Action<IWebHostBuilder> configure) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:CertSight", "Host=localhost;Database=certsight_unused");
            configure(builder);
        });
}
