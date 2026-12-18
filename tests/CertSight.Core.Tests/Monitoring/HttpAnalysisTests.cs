using CertSight.Core.Monitoring;

namespace CertSight.Core.Tests.Monitoring;

public sealed class HttpAnalysisTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly MonitoredDomain _domain = new(Guid.CreateVersion7(), Guid.CreateVersion7(), "www.client.ch", 443, "client.ch");

    [Fact]
    public void HeaderIssuesListMissingAndWeakHeaders()
    {
        var weak = Snapshot(new("max-age=86400", null, "sniff", null, null), httpsRedirect: false);
        var strong = Snapshot(new("max-age=31536000; includeSubDomains", "default-src 'self'; frame-ancestors 'none'", "nosniff", "no-referrer"), true);

        Assert.Equal(
            ["HSTS max-age inférieur à 6 mois", "CSP absente", "X-Content-Type-Options: nosniff absent", "Referrer-Policy absente",
                "protection contre l'intégration (X-Frame-Options ou frame-ancestors) absente", "HTTP ne redirige pas vers HTTPS"],
            HttpAnalysis.HeaderIssues(weak));
        Assert.Empty(HttpAnalysis.HeaderIssues(strong));
    }

    [Theory]
    [InlineData("max-age=31536000", 31536000)]
    [InlineData("includeSubDomains; max-age=\"600\"", 600)]
    [InlineData("max-age=-1", null)]
    [InlineData("preload", null)]
    public void ReadsTheHstsMaxAge(string header, int? expected) => Assert.Equal(expected, HttpAnalysis.HstsMaxAge(header));

    [Fact]
    public void SlowResponsesNeedABaselineAndAClearDegradation()
    {
        Assert.Null(HttpAnalysis.Baseline([200, 210]));
        Assert.Equal(210, HttpAnalysis.Baseline([200, 5000, 210]));
        Assert.True(HttpAnalysis.IsSlow(1300, 200));
        Assert.False(HttpAnalysis.IsSlow(900, 200));
        Assert.False(HttpAnalysis.IsSlow(4000, 1500));
    }

    [Fact]
    public void RemovedHeadersAreComparedWithThePreviousSuccessfulCheck()
    {
        var previous = Snapshot(new("max-age=31536000", "default-src 'self'", "nosniff"));
        var latest = new HttpCheckSnapshot(_domain, _now, Result(new("max-age=31536000")), previous);
        var afterFailure = new HttpCheckSnapshot(_domain, _now, HttpCheckResult.Failure("Délai dépassé."), previous);

        Assert.Equal(["Content-Security-Policy", "X-Content-Type-Options"], latest.RemovedHeaders);
        Assert.Empty(afterFailure.RemovedHeaders);
    }

    [Theory]
    [InlineData("/", true)]
    [InlineData("/health?full=1", true)]
    [InlineData("", false)]
    [InlineData("health", false)]
    [InlineData("//evil.example/", false)]
    [InlineData("/a b", false)]
    [InlineData("/page#top", false)]
    [InlineData("/\\evil", false)]
    public void ValidatesTheHttpPath(string path, bool valid) => Assert.Equal(valid, MonitoredDomain.IsValidHttpPath(path));

    [Theory]
    [InlineData(443, TlsMode.Direct, false, true)]
    [InlineData(8443, TlsMode.Direct, false, true)]
    [InlineData(993, TlsMode.Direct, false, false)]
    [InlineData(587, TlsMode.SmtpStartTls, false, false)]
    [InlineData(443, TlsMode.Direct, true, false)]
    public void WebsiteCheckOnlyAppliesToHttpsPorts(int port, TlsMode mode, bool excluded, bool applies)
    {
        var domain = new MonitoredDomain(Guid.CreateVersion7(), Guid.CreateVersion7(), "www.client.ch", port, "client.ch");
        domain.ChangeAnalyses(mode, AnalysisOptions.None);
        domain.ChangeHttp("/", null, excluded);

        Assert.Equal(applies, domain.HttpApplies);
    }

    [Fact]
    public void HttpSettingsOfADomainAreNormalized()
    {
        _domain.ChangeHttp("  ", "  Bienvenue  ", excluded: true);

        Assert.Equal(("/", "Bienvenue", true), (_domain.HttpPath, _domain.ExpectedKeyword, _domain.HttpExcluded));
        Assert.Throws<ArgumentException>(() => _domain.ChangeHttp("http://evil.example/", null, false));
        Assert.Throws<ArgumentException>(() => _domain.ChangeHttp("/", new string('a', MonitoredDomain.ExpectedKeywordMaxLength + 1), false));
    }

    private static HttpCheckResult Result(SecurityHeaders headers, bool? httpsRedirect = true) =>
        new(true, null) { StatusCode = 200, ResponseTimeMs = 100, Headers = headers, HttpsRedirect = httpsRedirect };

    private HttpCheckSnapshot Snapshot(SecurityHeaders headers, bool? httpsRedirect = true) => new(_domain, _now, Result(headers, httpsRedirect));
}
