namespace CertSight.Core.Monitoring;

/// <summary>Certificate presented by a host. Captured even when it is invalid (expired, untrusted, wrong name).</summary>
public sealed record SslCheckResult(
    bool Succeeded,
    string? Error,
    string? Subject = null,
    string? Issuer = null,
    DateTimeOffset? NotBefore = null,
    DateTimeOffset? NotAfter = null,
    string? Thumbprint = null,
    IReadOnlyList<string>? SubjectAlternativeNames = null,
    bool ChainValid = false,
    string? ChainStatus = null,
    bool HostnameMatches = false)
{
    /// <summary>Negotiated protocol, e.g. <c>TLS 1.3</c>.</summary>
    public string? TlsProtocol { get; init; }

    public string? CipherSuite { get; init; }

    /// <summary><c>RSA</c>, <c>ECDSA</c> or the OID name of another algorithm.</summary>
    public string? KeyAlgorithm { get; init; }

    public int? KeySize { get; init; }

    /// <summary>Signature algorithm of the certificate, e.g. <c>sha256RSA</c>.</summary>
    public string? SignatureAlgorithm { get; init; }

    public bool SelfSigned { get; init; }

    /// <summary>Signed Certificate Timestamps embedded in the certificate (Certificate Transparency); <see langword="null"/> when not measured.</summary>
    public int? SctCount { get; init; }

    /// <summary>Certificates above the leaf, as built by the checker (intermediates, then the root when it is known).</summary>
    public IReadOnlyList<CertificateChainElement> Chain { get; init; } = [];

    /// <summary>Result per address when every A/AAAA address is checked; empty otherwise.</summary>
    public IReadOnlyList<TlsEndpointResult> Endpoints { get; init; } = [];

    /// <summary>Obsolete protocols still accepted (<c>TLS 1.0</c>, <c>TLS 1.1</c>); <see langword="null"/> when not tested.</summary>
    public IReadOnlyList<string>? LegacyProtocols { get; init; }

    public static SslCheckResult Failure(string error) => new(false, error);
}

public sealed class CertificateChainElement
{
    public const int TextMaxLength = 500;

    public CertificateChainElement(string subject, string issuer, DateTimeOffset notAfter, string? signatureAlgorithm)
    {
        Subject = Truncate(subject);
        Issuer = Truncate(issuer);
        NotAfter = notAfter;
        SignatureAlgorithm = signatureAlgorithm;
    }

    public string Subject { get; private set; }

    public string Issuer { get; private set; }

    public DateTimeOffset NotAfter { get; private set; }

    public string? SignatureAlgorithm { get; private set; }

    public bool IsSelfSigned => Subject == Issuer;

    private static string Truncate(string value) => value.Length > TextMaxLength ? value[..TextMaxLength] : value;
}

public sealed class TlsEndpointResult
{
    public TlsEndpointResult(string address, string? thumbprint, DateTimeOffset? notAfter, string? error)
    {
        Address = address;
        Thumbprint = thumbprint;
        NotAfter = notAfter;
        Error = error is { Length: > CertificateChainElement.TextMaxLength } e ? e[..CertificateChainElement.TextMaxLength] : error;
    }

    public string Address { get; private set; }

    public string? Thumbprint { get; private set; }

    public DateTimeOffset? NotAfter { get; private set; }

    public string? Error { get; private set; }
}

public interface ISslCertificateChecker
{
    Task<SslCheckResult> CheckAsync(string hostname, int port, SslCheckOptions checkOptions, CancellationToken cancellationToken);
}
