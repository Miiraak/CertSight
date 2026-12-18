using CertSight.Core.Monitoring;

namespace CertSight.Core.Tests.Monitoring;

public sealed class DomainRegistrationAnalysisTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly MonitoredDomain _domain = new(Guid.CreateVersion7(), Guid.CreateVersion7(), "www.client.ch", 443, "client.ch");

    [Theory]
    [InlineData("client hold", 1)]
    [InlineData("serverHold https://icann.org/epp#serverHold", 1)]
    [InlineData("redemption period", 1)]
    [InlineData("pendingDelete", 1)]
    [InlineData("client transfer prohibited", 0)]
    [InlineData("active", 0)]
    public void CriticalStatusesAreRecognizedInRdapAndWhoisForms(string status, int expected) =>
        Assert.Equal(expected, DomainRegistrationAnalysis.CriticalStatuses([status]).Count);

    [Theory]
    [InlineData(new[] { "client transfer prohibited" }, true, true)]
    [InlineData(new[] { "serverTransferProhibited" }, false, true)]
    [InlineData(new[] { "active" }, true, false)]
    [InlineData(new[] { "active" }, false, null)]
    [InlineData(new string[0], true, null)]
    public void TransferLockIsOnlyJudgedForEppRegistries(string[] statuses, bool eppRegistry, bool? expected) =>
        Assert.Equal(expected, DomainRegistrationAnalysis.TransferLocked(statuses, eppRegistry));

    [Fact]
    public void RegistrarAndNameServerChangesAreComparedWithinTheSameProtocol()
    {
        var first = Snapshot(new(true, null, "Registrar SA", NameServers: ["NS1.dns.example.", "ns2.dns.example"]));

        var same = Snapshot(new(true, null, "registrar sa ", NameServers: ["ns2.dns.example", "ns1.dns.example"]), first);
        var changed = Snapshot(new(true, null, "Other SA", NameServers: ["ns1.other.example"]), first);
        var fromWhois = Snapshot(new(true, null, "Other SA", NameServers: ["ns1.other.example"], Source: RegistrationSource.Whois), first);
        var unknown = Snapshot(new(true, null, null, NameServers: []), first);

        Assert.Equal(["ns1.dns.example", "ns2.dns.example"], first.NameServers);
        Assert.False(same.RegistrarChanged || same.NameServersChanged);
        Assert.True(changed.RegistrarChanged && changed.NameServersChanged);
        Assert.False(fromWhois.RegistrarChanged || fromWhois.NameServersChanged);
        Assert.False(unknown.RegistrarChanged || unknown.NameServersChanged);
    }

    [Fact]
    public void RegistrationAlerts()
    {
        var previous = Snapshot(new(true, null, "Registrar SA", NameServers: ["ns1.dns.example"]));
        var latest = Snapshot(
            new(true, null, "Other SA", Statuses: ["client hold", "active"], NameServers: ["ns1.other.example"], TransferLocked: false), previous);

        var conditions = AlertEvaluator.Evaluate(new DomainSignals(null, null, latest, 0, 0), _now).ToDictionary(c => c.Type);

        Assert.Equal(AlertSeverity.Critical, conditions[AlertType.DomainStatusCritical].Severity);
        Assert.Contains("clientHold", conditions[AlertType.DomainStatusCritical].Message, StringComparison.Ordinal);
        Assert.Equal(AlertSeverity.Warning, conditions[AlertType.DomainRegistrarChanged].Severity);
        Assert.Contains("ns1.other.example", conditions[AlertType.DomainNameServersChanged].Message, StringComparison.Ordinal);
        Assert.Equal(AlertSeverity.Info, conditions[AlertType.DomainTransferUnlocked].Severity);
    }

    [Fact]
    public void UntrustedRegistrationDataIsBounded()
    {
        var snapshot = Snapshot(new(
            true, null, Statuses: [.. Enumerable.Repeat(new string('s', 500), 50)],
            NameServers: [.. Enumerable.Range(0, 50).Select(i => $"ns{i}.dns.example")]));

        Assert.Equal(DomainRegistrationSnapshot.MaxStatuses, snapshot.Statuses.Length);
        Assert.All(snapshot.Statuses, s => Assert.Equal(SslCertificateSnapshot.ShortTextMaxLength, s.Length));
        Assert.Equal(DomainRegistrationSnapshot.MaxNameServers, snapshot.NameServers.Length);
    }

    private DomainRegistrationSnapshot Snapshot(DomainRegistrationResult result, DomainRegistrationSnapshot? previous = null) =>
        new(_domain, _now, result, previous);
}
