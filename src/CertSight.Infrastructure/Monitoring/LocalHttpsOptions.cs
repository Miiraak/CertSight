namespace CertSight.Infrastructure.Monitoring;

public sealed class LocalHttpsOptions
{
    public const string SectionName = "LocalHttps";

    public bool Enabled { get; set; }

    public string CertificatePath { get; set; } = "";

    public string Password { get; set; } = "";

    public string[] Hosts { get; set; } = ["localhost"];
}
