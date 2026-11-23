using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class SslCertificateSnapshot : ITenantOwned
{
    public const int TextMaxLength = 1000;
    public const int ThumbprintLength = 64;

    private SslCertificateSnapshot()
    {
        SubjectAlternativeNames = [];
    }

    public SslCertificateSnapshot(MonitoredDomain domain, DateTimeOffset checkedAt, SslCheckResult result, bool certificateChanged)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(result);

        Id = Guid.CreateVersion7();
        MspAccountId = domain.MspAccountId;
        MonitoredDomainId = domain.Id;
        CheckedAt = checkedAt;
        Succeeded = result.Succeeded;
        Error = Truncate(result.Error);
        Subject = Truncate(result.Subject);
        Issuer = Truncate(result.Issuer);
        NotBefore = result.NotBefore;
        NotAfter = result.NotAfter;
        Thumbprint = result.Thumbprint;
        SubjectAlternativeNames = [.. result.SubjectAlternativeNames ?? []];
        ChainValid = result.ChainValid;
        ChainStatus = Truncate(result.ChainStatus);
        HostnameMatches = result.HostnameMatches;
        CertificateChanged = certificateChanged;
    }

    public Guid Id { get; private set; }

    public Guid MspAccountId { get; private set; }

    public Guid MonitoredDomainId { get; private set; }

    public DateTimeOffset CheckedAt { get; private set; }

    /// <summary>A certificate was obtained; <see langword="false"/> when the host was unreachable or blocked.</summary>
    public bool Succeeded { get; private set; }

    public string? Error { get; private set; }

    public string? Subject { get; private set; }

    public string? Issuer { get; private set; }

    public DateTimeOffset? NotBefore { get; private set; }

    public DateTimeOffset? NotAfter { get; private set; }

    /// <summary>SHA-256 fingerprint, hexadecimal.</summary>
    public string? Thumbprint { get; private set; }

    public string[] SubjectAlternativeNames { get; private set; }

    public bool ChainValid { get; private set; }

    public string? ChainStatus { get; private set; }

    public bool HostnameMatches { get; private set; }

    /// <summary>The fingerprint differs from the previous successful check.</summary>
    public bool CertificateChanged { get; private set; }

    private static string? Truncate(string? value) =>
        value is { Length: > TextMaxLength } ? value[..TextMaxLength] : value;
}
