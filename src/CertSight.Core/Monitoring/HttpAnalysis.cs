using System.Globalization;

namespace CertSight.Core.Monitoring;

/// <summary>Rules on website checks: security headers and response time.</summary>
public static class HttpAnalysis
{
    /// <summary>HSTS below six months is too short to protect returning visitors.</summary>
    public const int MinHstsMaxAgeSeconds = 15_768_000;

    /// <summary>Number of previous response times needed before a degradation is reported.</summary>
    public const int MinBaselineSamples = 3;

    public const int BaselineSamples = 10;

    /// <summary>Header names, as displayed, of the security headers present in a check.</summary>
    public static IReadOnlyList<string> PresentHeaders(HttpCheckSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var headers = new List<string>();
        Add(headers, "Strict-Transport-Security", snapshot.StrictTransportSecurity);
        Add(headers, "Content-Security-Policy", snapshot.ContentSecurityPolicy);
        Add(headers, "X-Content-Type-Options", snapshot.ContentTypeOptions);
        Add(headers, "Referrer-Policy", snapshot.ReferrerPolicy);
        Add(headers, "X-Frame-Options", snapshot.FrameOptions);
        return headers;
    }

    /// <summary>Missing or weak security headers of a successful check, in French for display and grading.</summary>
    public static IReadOnlyList<string> HeaderIssues(HttpCheckSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var issues = new List<string>();
        if (snapshot.StrictTransportSecurity is not { } hsts)
        {
            issues.Add("HSTS absent");
        }
        else
        {
            var maxAge = HstsMaxAge(hsts);
            if (maxAge is null || maxAge < MinHstsMaxAgeSeconds)
            {
                issues.Add("HSTS max-age inférieur à 6 mois");
            }
        }

        if (snapshot.ContentSecurityPolicy is null)
        {
            issues.Add("CSP absente");
        }

        if (!string.Equals(snapshot.ContentTypeOptions?.Trim(), "nosniff", StringComparison.OrdinalIgnoreCase))
        {
            issues.Add("X-Content-Type-Options: nosniff absent");
        }

        if (snapshot.ReferrerPolicy is null)
        {
            issues.Add("Referrer-Policy absente");
        }

        var frameAncestors = snapshot.ContentSecurityPolicy?.Contains("frame-ancestors", StringComparison.OrdinalIgnoreCase) == true;
        if (snapshot.FrameOptions is null && !frameAncestors)
        {
            issues.Add("protection contre l'intégration (X-Frame-Options ou frame-ancestors) absente");
        }

        if (snapshot.HttpsRedirect == false)
        {
            issues.Add("HTTP ne redirige pas vers HTTPS");
        }

        return issues;
    }

    public static int? HstsMaxAge(string hsts)
    {
        ArgumentNullException.ThrowIfNull(hsts);
        foreach (var directive in hsts.Split(';', StringSplitOptions.TrimEntries))
        {
            var parts = directive.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts[0].Equals("max-age", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(parts[1].Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
            {
                return seconds;
            }
        }

        return null;
    }

    /// <summary>Median of the previous response times, or <see langword="null"/> without enough samples.</summary>
    public static int? Baseline(IEnumerable<int> previousResponseTimes)
    {
        ArgumentNullException.ThrowIfNull(previousResponseTimes);
        var samples = previousResponseTimes.Take(BaselineSamples).Order().ToList();
        return samples.Count < MinBaselineSamples ? null : samples[samples.Count / 2];
    }

    /// <summary>Slower than three times the usual time and by at least one second.</summary>
    public static bool IsSlow(int responseTimeMs, int baselineMs) =>
        responseTimeMs > baselineMs * 3 && responseTimeMs - baselineMs >= 1000;

    private static void Add(List<string> headers, string name, string? value)
    {
        if (value is not null)
        {
            headers.Add(name);
        }
    }
}
