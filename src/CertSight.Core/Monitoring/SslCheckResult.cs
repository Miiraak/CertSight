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
    public static SslCheckResult Failure(string error) => new(false, error);
}

public interface ISslCertificateChecker
{
    Task<SslCheckResult> CheckAsync(string hostname, int port, CancellationToken cancellationToken);
}
