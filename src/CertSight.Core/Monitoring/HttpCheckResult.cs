namespace CertSight.Core.Monitoring;

/// <summary>One redirect followed by the website check.</summary>
public sealed class HttpRedirect
{
    public const int LocationMaxLength = 500;

    public HttpRedirect(int statusCode, string location)
    {
        ArgumentNullException.ThrowIfNull(location);
        StatusCode = statusCode;
        Location = location.Length > LocationMaxLength ? location[..LocationMaxLength] : location;
    }

    public int StatusCode { get; private set; }

    public string Location { get; private set; }
}

/// <summary>Security headers of the final response; <see langword="null"/> when absent.</summary>
public sealed record SecurityHeaders(
    string? StrictTransportSecurity = null,
    string? ContentSecurityPolicy = null,
    string? ContentTypeOptions = null,
    string? ReferrerPolicy = null,
    string? FrameOptions = null);

/// <summary>
/// Result of a website check. <see cref="Succeeded"/> means the site answered with a status below 400 (and the expected content when
/// one is configured is reported separately in <see cref="KeywordFound"/>).
/// </summary>
public sealed record HttpCheckResult(bool Succeeded, string? Error)
{
    public int? StatusCode { get; init; }

    /// <summary>Time until the headers of the final response, redirects included.</summary>
    public int? ResponseTimeMs { get; init; }

    public string? FinalUrl { get; init; }

    public IReadOnlyList<HttpRedirect> Redirects { get; init; } = [];

    /// <summary>Whether <c>http://</c> on port 80 redirects to HTTPS; <see langword="null"/> when port 80 did not answer or was not tested.</summary>
    public bool? HttpsRedirect { get; init; }

    public SecurityHeaders Headers { get; init; } = new();

    /// <summary><see langword="null"/> when no keyword is configured or no page was read.</summary>
    public bool? KeywordFound { get; init; }

    public static HttpCheckResult Failure(string error) => new(false, error);
}

/// <param name="Path">Absolute path requested on the host.</param>
/// <param name="ExpectedKeyword">Text searched in the page, case-insensitive; <see langword="null"/> when the content is not checked.</param>
public sealed record HttpCheckOptions(string Path = "/", string? ExpectedKeyword = null);

public interface IHttpChecker
{
    Task<HttpCheckResult> CheckAsync(string hostname, int port, HttpCheckOptions checkOptions, CancellationToken cancellationToken);
}
