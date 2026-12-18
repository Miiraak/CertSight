namespace CertSight.Core.Monitoring;

[Flags]
public enum CheckKinds
{
    None = 0,
    Ssl = 1,
    Dns = 2,

    /// <summary>Domain registration (RDAP): registrar and expiration of the domain name.</summary>
    Registration = 4,

    /// <summary>Website: availability, redirects, security headers and expected content.</summary>
    Http = 8,

    All = Ssl | Dns | Registration | Http,
}
