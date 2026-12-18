using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

/// <summary>Result of one website check of a domain.</summary>
public sealed class HttpCheckSnapshot : ITenantOwned
{
    public const int MaxRedirects = 5;
    public const int HeaderMaxLength = 1000;

    private HttpCheckSnapshot()
    {
        Redirects = [];
        RemovedHeaders = [];
    }

    /// <param name="previous">Latest successful check of the domain, used to detect a security header that disappeared.</param>
    public HttpCheckSnapshot(MonitoredDomain domain, DateTimeOffset checkedAt, HttpCheckResult result, HttpCheckSnapshot? previous = null)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(result);

        Id = Guid.CreateVersion7();
        MspAccountId = domain.MspAccountId;
        MonitoredDomainId = domain.Id;
        CheckedAt = checkedAt;
        Succeeded = result.Succeeded;
        Error = Truncate(result.Error, SslCertificateSnapshot.TextMaxLength);
        StatusCode = result.StatusCode;
        ResponseTimeMs = result.ResponseTimeMs;
        FinalUrl = Truncate(result.FinalUrl, HttpRedirect.LocationMaxLength);
        Redirects = [.. result.Redirects.Take(MaxRedirects)];
        HttpsRedirect = result.HttpsRedirect;
        StrictTransportSecurity = Truncate(result.Headers.StrictTransportSecurity, HeaderMaxLength);
        ContentSecurityPolicy = Truncate(result.Headers.ContentSecurityPolicy, HeaderMaxLength);
        ContentTypeOptions = Truncate(result.Headers.ContentTypeOptions, HeaderMaxLength);
        ReferrerPolicy = Truncate(result.Headers.ReferrerPolicy, HeaderMaxLength);
        FrameOptions = Truncate(result.Headers.FrameOptions, HeaderMaxLength);
        KeywordFound = result.KeywordFound;
        RemovedHeaders = result.Succeeded && previous is { Succeeded: true }
            ? [.. HttpAnalysis.PresentHeaders(previous).Except(HttpAnalysis.PresentHeaders(this))]
            : [];
    }

    public Guid Id { get; private set; }

    public Guid MspAccountId { get; private set; }

    public Guid MonitoredDomainId { get; private set; }

    public DateTimeOffset CheckedAt { get; private set; }

    public bool Succeeded { get; private set; }

    public string? Error { get; private set; }

    public int? StatusCode { get; private set; }

    public int? ResponseTimeMs { get; private set; }

    public string? FinalUrl { get; private set; }

    public List<HttpRedirect> Redirects { get; private set; }

    public bool? HttpsRedirect { get; private set; }

    public string? StrictTransportSecurity { get; private set; }

    public string? ContentSecurityPolicy { get; private set; }

    public string? ContentTypeOptions { get; private set; }

    public string? ReferrerPolicy { get; private set; }

    public string? FrameOptions { get; private set; }

    public bool? KeywordFound { get; private set; }

    /// <summary>Security headers present in the previous successful check and missing now.</summary>
    public string[] RemovedHeaders { get; private set; }

    private static string? Truncate(string? value, int maxLength) => value is { } text && text.Length > maxLength ? text[..maxLength] : value;
}
