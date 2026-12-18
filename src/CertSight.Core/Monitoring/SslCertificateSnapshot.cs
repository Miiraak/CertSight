using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class SslCertificateSnapshot : ITenantOwned
{
    public const int TextMaxLength = 1000;
    public const int ThumbprintLength = 64;
    public const int ShortTextMaxLength = 100;
    public const int MaxChainLength = 10;
    public const int MaxEndpoints = 16;

    private SslCertificateSnapshot()
    {
        SubjectAlternativeNames = [];
        Chain = [];
        Endpoints = [];
    }

    public SslCertificateSnapshot(MonitoredDomain domain, DateTimeOffset checkedAt, SslCheckResult result, bool certificateChanged, bool issuerChanged = false)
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
        IssuerChanged = issuerChanged;
        TlsProtocol = result.TlsProtocol;
        CipherSuite = Truncate(result.CipherSuite, ShortTextMaxLength);
        KeyAlgorithm = Truncate(result.KeyAlgorithm, ShortTextMaxLength);
        KeySize = result.KeySize;
        SignatureAlgorithm = Truncate(result.SignatureAlgorithm, ShortTextMaxLength);
        SelfSigned = result.SelfSigned;
        SctCount = result.SctCount;
        Chain = [.. result.Chain.Take(MaxChainLength)];
        Endpoints = [.. result.Endpoints.Take(MaxEndpoints)];
        LegacyProtocols = result.LegacyProtocols is null ? null : [.. result.LegacyProtocols];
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

    /// <summary>The issuing authority differs from the previous successful check (not a simple renewal).</summary>
    public bool IssuerChanged { get; private set; }

    public string? TlsProtocol { get; private set; }

    public string? CipherSuite { get; private set; }

    public string? KeyAlgorithm { get; private set; }

    public int? KeySize { get; private set; }

    public string? SignatureAlgorithm { get; private set; }

    public bool SelfSigned { get; private set; }

    /// <summary><see langword="null"/> for snapshots taken before the TLS analysis existed.</summary>
    public int? SctCount { get; private set; }

    public List<CertificateChainElement> Chain { get; private set; }

    public List<TlsEndpointResult> Endpoints { get; private set; }

    /// <summary>Obsolete protocols still accepted; <see langword="null"/> when not tested.</summary>
    public string[]? LegacyProtocols { get; private set; }

    private static string? Truncate(string? value, int maxLength = TextMaxLength) =>
        value is { Length: var length } && length > maxLength ? value[..maxLength] : value;
}
