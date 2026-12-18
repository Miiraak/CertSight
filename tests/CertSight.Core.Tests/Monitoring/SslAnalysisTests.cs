using CertSight.Core.Monitoring;

namespace CertSight.Core.Tests.Monitoring;

public sealed class SslAnalysisTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StrongConfigurationHasNoWeaknessOrExtraAlert()
    {
        var snapshot = Snapshot(Strong());

        Assert.Empty(SslAnalysis.Weaknesses(snapshot));
        Assert.Null(SslAnalysis.IntermediateExpiringFirst(snapshot));
        Assert.Empty(SslAnalysis.InconsistentEndpoints(snapshot));
        Assert.Empty(AlertEvaluator.Evaluate(new(snapshot, null, null, 0, 0), _now));
    }

    [Fact]
    public void WeakProtocolKeySignatureAndMissingSctAreReported()
    {
        var snapshot = Snapshot(Strong() with
        {
            TlsProtocol = "TLS 1.1",
            LegacyProtocols = ["TLS 1.0", "TLS 1.1"],
            KeyAlgorithm = "RSA",
            KeySize = 1024,
            SignatureAlgorithm = "sha1RSA",
            SctCount = 0,
            Chain = [new("CN=Intermediate", "CN=Root", _now.AddYears(2), "sha1RSA"), new("CN=Root", "CN=Root", _now.AddYears(5), "sha1RSA")],
        });

        var weaknesses = SslAnalysis.Weaknesses(snapshot);

        Assert.Equal(6, weaknesses.Count);
        Assert.Contains(weaknesses, w => w.Contains("TLS 1.1", StringComparison.Ordinal));
        Assert.Contains(weaknesses, w => w.Contains("TLS 1.0, TLS 1.1", StringComparison.Ordinal));
        Assert.Contains("clé RSA de 1024 bits", weaknesses);
        Assert.Contains("signature sha1RSA", weaknesses);
        Assert.Contains(weaknesses, w => w.Contains("CN=Intermediate", StringComparison.Ordinal));
        Assert.Contains(weaknesses, w => w.Contains("SCT", StringComparison.Ordinal));
        var condition = Assert.Single(AlertEvaluator.Evaluate(new(snapshot, null, null, 0, 0), _now));
        Assert.Equal((AlertType.SslWeakConfiguration, AlertSeverity.Warning), (condition.Type, condition.Severity));
    }

    [Fact]
    public void SnapshotTakenBeforeTheAnalysisRaisesNoWeakness()
    {
        var snapshot = Snapshot(new SslCheckResult(
            true, null, "CN=www.client.ch", "CN=CA", _now.AddDays(-10), _now.AddDays(80), "AAA", ["www.client.ch"], true, null, true));

        Assert.Null(snapshot.SctCount);
        Assert.Empty(SslAnalysis.Weaknesses(snapshot));
        Assert.Empty(AlertEvaluator.Evaluate(new(snapshot, null, null, 0, 0), _now));
    }

    [Theory]
    [InlineData("ECDSA", 256, false)]
    [InlineData("ECDSA", 224, true)]
    [InlineData("RSA", 2048, false)]
    [InlineData("RSA", 2047, true)]
    public void KeySizeThresholds(string algorithm, int size, bool weak) =>
        Assert.Equal(weak, SslAnalysis.Weaknesses(Snapshot(Strong() with { KeyAlgorithm = algorithm, KeySize = size })).Count > 0);

    [Fact]
    public void SelfSignedCertificateNeedsNoSctAndIsNamedInTheInvalidAlert()
    {
        var snapshot = Snapshot(Strong() with { ChainValid = false, SelfSigned = true, SctCount = 0 });

        Assert.Empty(SslAnalysis.Weaknesses(snapshot));
        var condition = Assert.Single(AlertEvaluator.Evaluate(new(snapshot, null, null, 0, 0), _now));
        Assert.Equal(AlertType.SslInvalid, condition.Type);
        Assert.Contains("auto-signé", condition.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(20, AlertSeverity.Warning)]
    [InlineData(5, AlertSeverity.Critical)]
    public void IntermediateExpiringBeforeTheLeafRaisesAnAlert(int days, AlertSeverity severity)
    {
        var snapshot = Snapshot(Strong() with
        {
            Chain = [new("CN=Intermediate", "CN=Root", _now.AddDays(days), "sha256RSA"), new("CN=Root", "CN=Root", _now.AddDays(1), "sha256RSA")],
        });

        Assert.Equal("CN=Intermediate", SslAnalysis.IntermediateExpiringFirst(snapshot)?.Subject);
        var condition = Assert.Single(AlertEvaluator.Evaluate(new(snapshot, null, null, 0, 0), _now));
        Assert.Equal((AlertType.SslIntermediateExpiration, severity), (condition.Type, condition.Severity));
    }

    [Fact]
    public void AddressesWithAnotherCertificateOrAnErrorAreInconsistent()
    {
        var same = Snapshot(Strong() with { Endpoints = [new("192.0.2.1", "AAA", _now.AddDays(60), null), new("2001:db8::1", "AAA", _now.AddDays(60), null)] });
        var mixed = Snapshot(Strong() with
        {
            Endpoints = [new("192.0.2.1", "AAA", _now.AddDays(60), null), new("192.0.2.2", "BBB", _now.AddDays(9), null), new("192.0.2.3", null, null, "Délai dépassé.")],
        });

        Assert.Empty(SslAnalysis.InconsistentEndpoints(same));
        Assert.Equal(["192.0.2.2", "192.0.2.3"], SslAnalysis.InconsistentEndpoints(mixed).Select(e => e.Address));
        var condition = Assert.Single(AlertEvaluator.Evaluate(new(mixed, null, null, 0, 0), _now));
        Assert.Equal(AlertType.SslEndpointMismatch, condition.Type);
        Assert.Contains("Délai dépassé.", condition.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CN=R10, O=Let's Encrypt, C=US", "CN=R11, O=Let's Encrypt, C=US", false)]
    [InlineData("CN=R11, O=Let's Encrypt, C=US", "CN=Sectigo RSA DV, O=Sectigo Limited, C=GB", true)]
    [InlineData("CN=Internal CA", "CN=Internal CA", false)]
    [InlineData("CN=Internal CA", "CN=Other CA", true)]
    [InlineData(null, "CN=Other CA", false)]
    public void IssuerChangeIgnoresIntermediatesOfTheSameAuthority(string? previous, string current, bool expected) =>
        Assert.Equal(expected, SslAnalysis.IsAnotherAuthority(previous, current));

    [Fact]
    public void IssuerChangeRaisesAWarning()
    {
        var domain = Domain();
        var snapshot = new SslCertificateSnapshot(domain, _now, Strong(), certificateChanged: true, issuerChanged: true);

        var conditions = AlertEvaluator.Evaluate(new(snapshot, null, null, 0, 0), _now);

        Assert.Equal([AlertType.SslChanged, AlertType.SslIssuerChanged], conditions.Select(c => c.Type));
        Assert.Equal(AlertSeverity.Warning, conditions[1].Severity);
    }

    [Fact]
    public void DomainOptionsExcludeAnalysesEnabledForTheAccount()
    {
        var domain = Domain();
        domain.ChangeAnalyses(TlsMode.SmtpStartTls, AnalysisOptions.SslLegacyProtocols);

        Assert.Equal(new SslCheckOptions(TlsMode.SmtpStartTls, AnalysisOptions.SslAllAddresses), domain.SslOptions(AnalysisOptions.All));
        Assert.Equal(new SslCheckOptions(TlsMode.SmtpStartTls, AnalysisOptions.None), domain.SslOptions(AnalysisOptions.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => domain.ChangeAnalyses((TlsMode)7, AnalysisOptions.None));
    }

    [Fact]
    public void SnapshotBoundsStoredLists()
    {
        var chain = Enumerable.Range(0, 20).Select(i => new CertificateChainElement($"CN={i}", "CN=Root", _now.AddYears(1), null)).ToList();
        var endpoints = Enumerable.Range(0, 40).Select(i => new TlsEndpointResult($"192.0.2.{i}", "AAA", null, new string('x', 900))).ToList();

        var snapshot = Snapshot(Strong() with { Chain = chain, Endpoints = endpoints });

        Assert.Equal(SslCertificateSnapshot.MaxChainLength, snapshot.Chain.Count);
        Assert.Equal(SslCertificateSnapshot.MaxEndpoints, snapshot.Endpoints.Count);
        Assert.Equal(CertificateChainElement.TextMaxLength, snapshot.Endpoints[0].Error!.Length);
    }

    private static SslCheckResult Strong() =>
        new(true, null, "CN=www.client.ch", "CN=R11, O=Let's Encrypt, C=US", _now.AddDays(-10), _now.AddDays(80), "AAA", ["www.client.ch"], true, null, true)
        {
            TlsProtocol = "TLS 1.3",
            KeyAlgorithm = "ECDSA",
            KeySize = 256,
            SignatureAlgorithm = "sha256RSA",
            SctCount = 2,
            LegacyProtocols = [],
            Chain = [new("CN=R11, O=Let's Encrypt, C=US", "CN=ISRG Root X1", _now.AddYears(2), "sha256RSA")],
        };

    private static MonitoredDomain Domain() => new(Guid.NewGuid(), Guid.NewGuid(), "www.client.ch", 443, "client.ch");

    private static SslCertificateSnapshot Snapshot(SslCheckResult result) => new(Domain(), _now, result, certificateChanged: false);
}
