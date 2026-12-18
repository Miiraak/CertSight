using System.Net;
using System.Security.Cryptography;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;
using DnsClient;
using DnsClient.Protocol;

namespace CertSight.Infrastructure.Tests.Monitoring;

public sealed class DnsAnalysisCheckerTests
{
    private const string Host = "www.client.ch";
    private const string Zone = "client.ch";

    [Fact]
    public async Task ReadsZoneMailSecurityAndInheritedCaa()
    {
        using var rsa = RSA.Create(1024);
        var resolver = new FakeResolver()
            .Add(Host, QueryType.A, A(Host, "93.184.216.34"))
            .Add(Zone, QueryType.CAA, new CaaRecord(Info(Zone, ResourceRecordType.CAA), 0, "issue", "letsencrypt.org"))
            .Add(Zone, QueryType.SOA, new SoaRecord(Info(Zone, ResourceRecordType.SOA), Name("ns1.client.ch"), Name("hostmaster.client.ch"), 2026010101, 1, 1, 1, 1))
            .Add(Zone, QueryType.DS, new DsRecord(Info(Zone, ResourceRecordType.DS), 12345, 13, 2, [0xAB, 0xCD]))
            .Add(Zone, QueryType.MX, new MxRecord(Info(Zone, ResourceRecordType.MX), 10, Name("mail.client.ch")))
            .Add(Zone, QueryType.TXT, Txt(Zone, "v=spf1 include:a.spf.example include:b.spf.example ~all"), Txt(Zone, "google-site-verification=x"))
            .Add("a.spf.example", QueryType.TXT, Txt("a.spf.example", "v=spf1 a mx ptr exists:x.example include:c.spf.example -all"))
            .Add("b.spf.example", QueryType.TXT, Txt("b.spf.example", "v=spf1 a:x.example mx:y.example a/24 include:a.spf.example -all"))
            .Add("c.spf.example", QueryType.TXT, Txt("c.spf.example", "v=spf1 a mx -all"))
            .Add("_dmarc." + Zone, QueryType.TXT, Txt("_dmarc." + Zone, "v=DMARC1; p=none; rua=mailto:dmarc@client.ch"))
            .Add("sel1._domainkey." + Zone, QueryType.TXT, Txt("sel1._domainkey." + Zone, "v=DKIM1; k=rsa; p=" + Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())))
            .Add("old._domainkey." + Zone, QueryType.TXT, Txt("old._domainkey." + Zone, "v=DKIM1; p="))
            .Add("_smtp._tls." + Zone, QueryType.TXT, Txt("_smtp._tls." + Zone, "v=TLSRPTv1; rua=mailto:tls@client.ch"));
        resolver.AuthenticData = true;

        var result = await Checker(resolver).CheckAsync(Host, Zone, new(DkimSelectors: ["sel1", "old", "missing"]), TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Error);
        Assert.Empty(result.FailedTypes);
        Assert.Equal(2026010101, result.SoaSerial);
        Assert.Equal(DnssecStatus.Valid, result.Dnssec);
        Assert.Contains(new DnsRecord("CAA", "0 issue letsencrypt.org"), result.Records);
        Assert.Contains(new DnsRecord("SOA", "ns1.client.ch. hostmaster.client.ch."), result.Records);
        var mail = Assert.IsType<MailSecurity>(result.Mail);
        Assert.True(mail.HasMx);
        Assert.Equal(["v=spf1 include:a.spf.example include:b.spf.example ~all"], mail.SpfRecords);
        Assert.True(mail.SpfLookups > DnsAnalysis.MaxSpfLookups, "Counting stops once the limit is exceeded.");
        Assert.StartsWith("v=DMARC1", mail.Dmarc, StringComparison.Ordinal);
        Assert.Null(mail.MtaSts);
        Assert.NotNull(mail.TlsRpt);
        Assert.Equal(
            [("sel1", true, false, (int?)1024), ("old", true, true, null), ("missing", false, false, null)],
            mail.Dkim.Select(k => (k.Selector, k.Found, k.Revoked, k.KeyBits)));
        Assert.Empty(result.NameServers);
        Assert.Empty(resolver.ServerQueries);
    }

    [Fact]
    public async Task DetectsDanglingCnameAndBrokenDnssec()
    {
        var resolver = new FakeResolver()
            .Answer(Host, QueryType.A, DnsHeaderResponseCode.NotExistentDomain,
                new CNameRecord(Info(Host, ResourceRecordType.CNAME), Name("gone.azurewebsites.net")))
            .Add(Zone, QueryType.DS, new DsRecord(Info(Zone, ResourceRecordType.DS), 1, 13, 2, [0x01]))
            .Answer(Zone, QueryType.SOA, DnsHeaderResponseCode.ServerFailure);

        var result = await Checker(resolver).CheckAsync(Host, Zone, DnsCheckOptions.Default, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal("gone.azurewebsites.net", result.DanglingCnameTarget);
        Assert.Equal(DnssecStatus.Broken, result.Dnssec);
        Assert.Equal(["SOA"], result.FailedTypes);
    }

    [Fact]
    public async Task UnsignedZoneAndNonValidatingResolverAreDistinguished()
    {
        var unsigned = await Checker(new FakeResolver()).CheckAsync(Host, Zone, DnsCheckOptions.Default, TestContext.Current.CancellationToken);
        var unverified = await Checker(new FakeResolver().Add(Zone, QueryType.DS, new DsRecord(Info(Zone, ResourceRecordType.DS), 1, 13, 2, [0x01])))
            .CheckAsync(Host, Zone, DnsCheckOptions.Default, TestContext.Current.CancellationToken);

        Assert.Equal(DnssecStatus.NotSigned, unsigned.Dnssec);
        Assert.Equal(DnssecStatus.Unverified, unverified.Dnssec);
    }

    [Fact]
    public async Task FailedMailQueryLeavesMailSecurityUnread()
    {
        var resolver = new FakeResolver { Failing = { ("_dmarc." + Zone, QueryType.TXT) } };

        var result = await Checker(resolver).CheckAsync(Host, Zone, DnsCheckOptions.Default, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Null(result.Mail);
        Assert.Equal(["MAIL"], result.FailedTypes);
        Assert.Contains("_dmarc", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuthoritativeServersAreQueriedOnlyOnAddressesAcceptedByTheGuard()
    {
        var resolver = new FakeResolver()
            .Add(Zone, QueryType.NS,
                new NsRecord(Info(Zone, ResourceRecordType.NS), Name("ns1.client.ch")),
                new NsRecord(Info(Zone, ResourceRecordType.NS), Name("ns2.client.ch")),
                new NsRecord(Info(Zone, ResourceRecordType.NS), Name("ns3.client.ch")),
                new NsRecord(Info(Zone, ResourceRecordType.NS), Name("lame.client.ch")))
            .Add("ns1.client.ch", QueryType.A, A("ns1.client.ch", "93.184.216.34"))
            .Add("ns2.client.ch", QueryType.A, A("ns2.client.ch", "93.184.216.35"))
            .Add("ns3.client.ch", QueryType.A, A("ns3.client.ch", "10.0.0.53"))
            .Add("lame.client.ch", QueryType.A, A("lame.client.ch", "93.184.216.36"));
        resolver.Servers[IPAddress.Parse("93.184.216.34")] = Soa(5, authoritative: true);
        resolver.Servers[IPAddress.Parse("93.184.216.35")] = Soa(4, authoritative: true);
        resolver.Servers[IPAddress.Parse("93.184.216.36")] = Soa(5, authoritative: false);

        var result = await Checker(resolver).CheckAsync(Host, Zone, new(AnalysisOptions.DnsAuthoritative), TestContext.Current.CancellationToken);

        Assert.Equal(
            [("lame.client.ch", (long?)null, true), ("ns1.client.ch", 5, false), ("ns2.client.ch", 4, false), ("ns3.client.ch", null, true)],
            result.NameServers.Select(ns => (ns.Name, ns.Serial, ns.Error is not null)));
        Assert.Contains("non autoritaire", result.NameServers[0].Error, StringComparison.Ordinal);
        Assert.Contains("adresse privée", result.NameServers[3].Error, StringComparison.Ordinal);
        Assert.DoesNotContain(IPAddress.Parse("10.0.0.53"), resolver.ServerQueries);
        Assert.Equal(3, resolver.ServerQueries.Count);
    }

    private static DnsChecker Checker(FakeResolver resolver) =>
        new(resolver, new ServerNetworkPolicy(_ => Task.FromResult(false)), TimeSpan.FromSeconds(5));

    private static ResourceRecordInfo Info(string name, ResourceRecordType type) => new(name + ".", type, QueryClass.IN, 300, 0);

    private static DnsString Name(string name) => DnsString.Parse(name + ".");

    private static ARecord A(string name, string address) => new(Info(name, ResourceRecordType.A), IPAddress.Parse(address));

    private static TxtRecord Txt(string name, string text) => new(Info(name, ResourceRecordType.TXT), [text], [text]);

    private static DnsAnswer Soa(uint serial, bool authoritative) => new(
        DnsHeaderResponseCode.NoError,
        [new SoaRecord(Info(Zone, ResourceRecordType.SOA), Name("ns1.client.ch"), Name("hostmaster.client.ch"), serial, 1, 1, 1, 1)],
        false,
        authoritative);

    /// <summary>Fixed answers per name and type; unknown names answer NOERROR without records.</summary>
    private sealed class FakeResolver : IDnsResolver
    {
        private readonly Dictionary<(string, QueryType), DnsAnswer> _answers = [];

        public HashSet<(string, QueryType)> Failing { get; } = [];

        public Dictionary<IPAddress, DnsAnswer> Servers { get; } = [];

        public List<IPAddress> ServerQueries { get; } = [];

        public bool AuthenticData { get; set; }

        public FakeResolver Add(string name, QueryType type, params DnsResourceRecord[] records) =>
            Answer(name, type, DnsHeaderResponseCode.NoError, records);

        public FakeResolver Answer(string name, QueryType type, DnsHeaderResponseCode code, params DnsResourceRecord[] records)
        {
            _answers[(name, type)] = new DnsAnswer(code, records, false, false);
            return this;
        }

        public Task<DnsAnswer> QueryAsync(string name, QueryType type, CancellationToken cancellationToken)
        {
            if (Failing.Contains((name, type)))
            {
                throw new DnsResponseException("Simulated failure.");
            }

            var answer = _answers.GetValueOrDefault((name, type)) ?? new DnsAnswer(DnsHeaderResponseCode.NoError, [], false, false);
            return Task.FromResult(answer with { AuthenticData = AuthenticData });
        }

        public Task<DnsAnswer> QueryServerAsync(IPAddress server, string name, QueryType type, CancellationToken cancellationToken)
        {
            lock (ServerQueries)
            {
                ServerQueries.Add(server);
            }

            return Task.FromResult(Servers[server]);
        }
    }
}
