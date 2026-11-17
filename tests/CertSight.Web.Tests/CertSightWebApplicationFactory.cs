using CertSight.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace CertSight.Web.Tests;

/// <summary>
/// Runs the Web host in memory against the given database; no user secrets, development settings
/// or key ring of the developer's machine (in-memory Data Protection keys).
/// </summary>
internal sealed class CertSightWebApplicationFactory(
    string connectionString, bool registrationEnabled = true, Action<IServiceCollection>? configureTestServices = null)
    : WebApplicationFactory<Program>
{
    // Never opened by tests that do not touch the database.
    public const string UnusedConnectionString = "Host=localhost;Database=certsight_unused";

    /// <summary>HTTPS, so that the Secure authentication and antiforgery cookies are sent back.</summary>
    public HttpClient CreateHttpsClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString);
        builder.UseSetting("Registration:Enabled", registrationEnabled ? "true" : "false");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.ConfigureTestServices(services =>
        {
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            configureTestServices?.Invoke(services);
        });
    }
}
