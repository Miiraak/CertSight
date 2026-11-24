using CertSight.Infrastructure;
using CertSight.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CertSight.Web.Tests;

/// <summary>
/// Runs the Web host in memory against the given database; no user secrets, development settings
/// or key ring of the developer's machine (in-memory Data Protection keys).
/// With a database, public MSP registration is opened unless <paramref name="publicRegistration"/> is <c>false</c>,
/// so that tests can create several MSP accounts.
/// </summary>
internal sealed class CertSightWebApplicationFactory(
    string connectionString, bool registrationEnabled = true, Action<IServiceCollection>? configureTestServices = null,
    bool publicRegistration = true, string? smtpKeysPath = null)
    : WebApplicationFactory<Program>
{
    // Never opened by tests that do not touch the database.
    public const string UnusedConnectionString = "Host=localhost;Database=certsight_unused";

    /// <summary>HTTPS, so that the Secure authentication and antiforgery cookies are sent back.</summary>
    public HttpClient CreateHttpsClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        if (publicRegistration && connectionString != UnusedConnectionString)
        {
            using var scope = host.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ServerSettingsService>()
                .SetPublicRegistrationAsync(true, null, CancellationToken.None).GetAwaiter().GetResult();
        }

        return host;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString);
        builder.UseSetting("Registration:Enabled", registrationEnabled ? "true" : "false");
        if (smtpKeysPath is not null)
        {
            builder.UseSetting("DataProtection:KeysPath", smtpKeysPath);
        }
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.ConfigureTestServices(services =>
        {
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            configureTestServices?.Invoke(services);
        });
    }
}
