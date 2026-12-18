using CertSight.Core.Monitoring;

namespace CertSight.Core.Tests.Monitoring;

public sealed class DnsAnalysisTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("v=spf1 include:_spf.google.com ip4:192.0.2.0/24 ip6:2001:db8::/32 a mx:mail.example -all", 2, 0)]
    [InlineData("v=spf1 redirect=_spf.example exp=explain.example", 1, 0)]
    [InlineData("v=spf1 +all", 0, 1)]
    [InlineData("v=spf1 all", 0, 1)]
    [InlineData("v=spf1 ip4:300.1.1.1 include -all", 0, 1)]
    [InlineData("v=spf1 ip4:192.0.2.0/33 ~all", 0, 1)]
    [InlineData("v=spf1 ip6:192.0.2.1 ~all", 0, 1)]
    [InlineData("v=spf1 ++a ~all", 0, 1)]
    [InlineData("v=spf1 foo:bar ~all", 0, 1)]
    [InlineData("v=spf1 a mx ~all", 11, 1)]
    public void SpfRules(string record, int lookups, int expectedIssues) =>
        Assert.Equal(expectedIssues, DnsAnalysis.SpfIssues(record, lookups).Count);

    [Fact]
    public void MailIssuesCoverEveryRecord()
    {
        var mail = new MailSecurity(
            true, ["v=spf1 -all", "v=spf1 a -all"], null, "v=DMARC1; p=none", "v=STSv1", "v=TLSRPTv1",
            [new DkimKey("missing", false, false, null), new DkimKey("old", true, true, null), new DkimKey("weak", true, false, 512), new DkimKey("ok", true, false, 2048)]);

        var issues = DnsAnalysis.MailIssues(mail);

        Assert.Equal(7, issues.Count);
        Assert.Contains("2 enregistrements SPF (un seul est permis)", issues);
        Assert.Contains(issues, i => i.Contains("p=none", StringComparison.Ordinal));
        Assert.Contains(issues, i => i.Contains("« missing » introuvable", StringComparison.Ordinal));
        Assert.Contains(issues, i => i.Contains("« old » révoquée", StringComparison.Ordinal));
        Assert.Contains(issues, i => i.Contains("« weak » de 512 bits", StringComparison.Ordinal));
        Assert.Contains("enregistrement MTA-STS (_mta-sts) invalide", issues);
        Assert.Contains("enregistrement TLS-RPT (_smtp._tls) invalide", issues);
    }

    [Fact]
    public void DomainWithoutMailNeedsNoSpfOrDmarc()
    {
        Assert.Empty(DnsAnalysis.MailIssues(new MailSecurity(false, [], null, null, null, null, [])));
        Assert.Equal(
            ["aucun enregistrement SPF alors que le domaine reçoit du courrier", "aucun enregistrement DMARC (_dmarc)"],
            DnsAnalysis.MailIssues(new MailSecurity(true, [], null, null, null, null, [])));
        Assert.Empty(DnsAnalysis.MailIssues(new MailSecurity(
            true, ["v=spf1 mx -all"], 1, "v=DMARC1; p=reject; rua=mailto:d@client.ch", "v=STSv1; id=2026", "v=TLSRPTv1; rua=mailto:t@client.ch", [])));
        Assert.Empty(DnsAnalysis.MailIssues(null));
    }

    [Theory]
    [InlineData("CN=R11, O=Let's Encrypt, C=US", "CN=www", new[] { "0 issue letsencrypt.org" }, false)]
    [InlineData("CN=Sectigo RSA DV, O=Sectigo Limited, C=GB", "CN=www", new[] { "0 issue letsencrypt.org", "0 issue pki.goog" }, true)]
    [InlineData("CN=Sectigo RSA DV, O=Sectigo Limited, C=GB", "CN=www", new[] { "0 issue sectigo.com; validationmethods=dns-01" }, false)]
    [InlineData("CN=Sectigo RSA DV, O=Sectigo Limited, C=GB", "CN=www", new string[0], false)]
    [InlineData("CN=Private CA, O=Contoso", "CN=www", new[] { "0 issue letsencrypt.org" }, false)]
    [InlineData("CN=R11, O=Let's Encrypt, C=US", "CN=*.client.ch", new[] { "0 issue letsencrypt.org", "0 issuewild pki.goog" }, true)]
    [InlineData("CN=R11, O=Let's Encrypt, C=US", "CN=www", new[] { "0 issue ;" }, true)]
    [InlineData("CN=ZeroSSL RSA Domain Secure Site CA, O=ZeroSSL, C=AT", "CN=www", new[] { "0 issue sectigo.com" }, false)]
    [InlineData("CN=ZeroSSL RSA Domain Secure Site CA, O=ZeroSSL, C=AT", "CN=www", new[] { "0 issue zerossl.com" }, true)]
    public void CaaPolicyIsComparedWithTheCurrentAuthority(string issuer, string subject, string[] caa, bool mismatch)
    {
        var domain = Domain();
        var dns = new DnsRecordSnapshot(domain, _now, new DnsCheckResult(true, null, [.. caa.Select(c => new DnsRecord("CAA", c))]), null, null);
        var ssl = new SslCertificateSnapshot(
            domain, _now, new SslCheckResult(true, null, subject, issuer, _now, _now.AddDays(60), "AAA", [], true, null, true), false);

        Assert.Equal(mismatch, DnsAnalysis.CaaMismatch(dns, ssl) is not null);
        Assert.Equal(mismatch, AlertEvaluator.Evaluate(new(ssl, dns, null, 0, 0), _now).Any(c => c.Type == AlertType.DnsCaaMismatch));
    }

    [Fact]
    public void FailedTypeKeepsPreviousRecordsInsteadOfReportingADeletion()
    {
        var domain = Domain();
        var first = new DnsRecordSnapshot(domain, _now, new DnsCheckResult(true, null, [new("A", "192.0.2.1"), new("TXT", "v=spf1 -all")]), null, null);

        var second = new DnsRecordSnapshot(
            domain, _now.AddHours(1), new DnsCheckResult(true, "TXT: délai dépassé.", [new("A", "192.0.2.1")]) { FailedTypes = ["TXT"] },
            first.Records, first.Fingerprint);

        Assert.Equal(first.Records, second.Records);
        Assert.Empty(second.Changes);
        Assert.Equal(["TXT"], second.FailedTypes);
    }

    [Fact]
    public void SnapshotOfAnOlderFormatIsABaseline()
    {
        var domain = Domain();

        var snapshot = new DnsRecordSnapshot(
            domain, _now, new DnsCheckResult(true, null, [new("A", "192.0.2.1"), new("SOA", "ns1.client.ch. hostmaster.client.ch.")]),
            ["A 192.0.2.1", "CNAME edge.cdn.example"], previousFingerprint: null);

        Assert.Empty(snapshot.Changes);
    }

    [Fact]
    public void AddressChangesCanBeIgnoredPerDomain()
    {
        var domain = Domain();
        domain.ChangeAnalyses(TlsMode.Direct, AnalysisOptions.None, ignoreAddressChanges: true);
        var first = new DnsRecordSnapshot(domain, _now, new DnsCheckResult(true, null, [new("A", "192.0.2.1"), new("MX", "10 mail.client.ch")]), null, null);

        var second = new DnsRecordSnapshot(
            domain, _now.AddHours(1), new DnsCheckResult(true, null, [new("A", "192.0.2.2"), new("AAAA", "2001:db8::1"), new("MX", "20 mail.client.ch")]),
            first.Records, first.Fingerprint);

        Assert.Equal(["+ MX 20 mail.client.ch", "- MX 10 mail.client.ch"], second.Changes);
    }

    [Fact]
    public void DnsConditionsHaveTheirSeverities()
    {
        var dns = new DnsRecordSnapshot(Domain(), _now, new DnsCheckResult(true, null, [])
        {
            DanglingCnameTarget = "gone.example",
            Dnssec = DnssecStatus.Broken,
            Mail = new MailSecurity(true, [], null, null, null, null, []),
            NameServers = [new("ns1.client.ch", "93.184.216.34", 5, null), new("ns2.client.ch", "93.184.216.35", 4, null), new("ns3.client.ch", null, null, "délai dépassé")],
        }, null, null);

        var conditions = AlertEvaluator.Evaluate(new(null, dns, null, 0, 0), _now).ToDictionary(c => c.Type, c => c.Severity);

        Assert.Equal(
            new Dictionary<AlertType, AlertSeverity>
            {
                [AlertType.DnsDanglingCname] = AlertSeverity.Critical,
                [AlertType.DnssecBroken] = AlertSeverity.Critical,
                [AlertType.DnsMailSecurity] = AlertSeverity.Warning,
                [AlertType.DnsDelegation] = AlertSeverity.Warning,
            },
            conditions);
        Assert.Equal(2, DnsAnalysis.DelegationIssues(dns).Count);
    }

    [Fact]
    public void DkimSelectorsAreValidatedAndNormalized()
    {
        var domain = Domain();
        domain.ChangeAnalyses(TlsMode.Direct, AnalysisOptions.DnsAuthoritative, [" Selector1 ", "s2._x", "selector1"]);

        Assert.Equal(["selector1", "s2._x"], domain.DkimSelectors);
        Assert.Equal(AnalysisOptions.None, domain.DnsOptions(AnalysisOptions.All).Analyses);
        Assert.Throws<ArgumentException>(() => domain.ChangeAnalyses(TlsMode.Direct, AnalysisOptions.None, ["bad selector!"]));
        Assert.Throws<ArgumentException>(() => domain.ChangeAnalyses(TlsMode.Direct, AnalysisOptions.None, Enumerable.Range(0, 11).Select(i => $"s{i}")));
    }

    private static MonitoredDomain Domain() => new(Guid.NewGuid(), Guid.NewGuid(), "www.client.ch", 443, "client.ch");
}
