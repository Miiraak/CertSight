using CertSight.Core.Monitoring;

namespace CertSight.Core.Tests.Monitoring;

public sealed class DomainGraderTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly MonitoredDomain _domain = new(Guid.CreateVersion7(), Guid.CreateVersion7(), "www.client.ch", 443, "client.ch");

    [Fact]
    public void NoResultGivesNoGrade() => Assert.Null(DomainGrader.Grade(null, null, null, null, _now));

    [Theory]
    [InlineData(200, 'A', 100)]
    [InlineData(20, 'A', 95)]
    [InlineData(10, 'B', 85)]
    [InlineData(5, 'C', 70)]
    [InlineData(-1, 'F', 40)]
    public void CertificateExpiryLowersTheGrade(int days, char letter, int score)
    {
        var grade = DomainGrader.Grade(Ssl(_now.AddDays(days)), null, null, null, _now)!;

        Assert.Equal(letter, grade.Letter);
        Assert.Equal(score, grade.Score);
    }

    [Fact]
    public void ACriticalRegistryStatusGivesFWhateverTheScore()
    {
        var registration = new DomainRegistrationSnapshot(
            _domain, _now, new(true, null, "Registrar", null, _now.AddYears(1), ["clientHold"]));

        var grade = DomainGrader.Grade(Ssl(_now.AddDays(200)), null, registration, null, _now)!;

        Assert.Equal('F', grade.Letter);
        Assert.Equal(50, grade.Score);
        Assert.Equal("Statut critique du nom de domaine", Assert.Single(grade.Deductions).Reason);
    }

    [Fact]
    public void WebsiteIssuesAreCappedAndOldResultsIgnored()
    {
        var weak = new HttpCheckSnapshot(_domain, _now, new HttpCheckResult(true, null)
        {
            StatusCode = 200,
            ResponseTimeMs = 100,
            Headers = new(null, null, null, null, null),
            HttpsRedirect = false,
            KeywordFound = false,
        });
        var old = new HttpCheckSnapshot(_domain, _now.AddDays(-8), HttpCheckResult.Failure("Délai dépassé."));

        var grade = DomainGrader.Grade(null, null, null, weak, _now)!;

        Assert.Equal(100 - 15 - 10, grade.Score);
        Assert.Equal('C', grade.Letter);
        Assert.Null(DomainGrader.Grade(null, null, null, old, _now));
    }

    private SslCertificateSnapshot Ssl(DateTimeOffset notAfter) =>
        new(_domain, _now, new SslCheckResult(true, null, "CN=a", "CN=ca", notAfter.AddDays(-90), notAfter, "T", [], true, null, true), false);
}
