namespace CertSight.Web.Security;

internal static class LocalHttpsExtensions
{
    public static void AddLocalHttps(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<LocalHttpsOptions>()
            .BindConfiguration(LocalHttpsOptions.SectionName)
            .Validate(options => !options.Enabled || (!string.IsNullOrWhiteSpace(options.CertificatePath)
                && Path.IsPathFullyQualified(options.CertificatePath)), "LocalHttps:CertificatePath must be an absolute file path.")
            .Validate(options => !options.Enabled || options.Password.Length >= 12, "LocalHttps:Password must contain at least 12 characters.")
            .ValidateOnStart();
        builder.Services.AddSingleton<LocalCertificateService>();
        builder.WebHost.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https =>
        {
            var certificates = options.ApplicationServices.GetRequiredService<LocalCertificateService>();
            if (certificates.Enabled)
            {
                https.ServerCertificateSelector = (_, _) => certificates.GetCertificate();
            }
        }));
    }

    public static void MapLocalCertificate(this WebApplication app) =>
        app.MapGet("/admin/server/certificate/download", (LocalCertificateService certificates, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return certificates.Enabled
                ? Results.File(certificates.ExportPublicCertificate(), "application/pkix-cert", "certsight-local.cer")
                : Results.NotFound();
        }).RequireAuthorization(AuthorizationPolicies.RequireServerAdmin);
}
