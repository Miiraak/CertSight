using CertSight.Core.Monitoring;

namespace CertSight.Core.Tests.Monitoring;

public sealed class ExpirationAndDnsTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(60, ExpirationSeverity.Valid)]
    [InlineData(30, ExpirationSeverity.Notice)]
    [InlineData(15, ExpirationSeverity.Notice)]
    [InlineData(14, ExpirationSeverity.Warning)]
    [InlineData(8, ExpirationSeverity.Warning)]
    [InlineData(7, ExpirationSeverity.Critical)]
    [InlineData(1, ExpirationSeverity.Critical)]
    [InlineData(0, ExpirationSeverity.Expired)]
    [InlineData(-3, ExpirationSeverity.Expired)]
    public void EvaluatesExpirationThresholds(int days, ExpirationSeverity expected) =>
        Assert.Equal(expected, ExpirationEvaluator.Evaluate(_now.AddDays(days), _now));

    [Fact]
    public void CountsWholeDaysRemaining() =>
        Assert.Equal(9, ExpirationEvaluator.DaysRemaining(_now.AddDays(9.8), _now));

    [Fact]
    public void ExpiredCertificateIsReportedBeforeInvalidChain()
    {
        var snapshot = Snapshot(new SslCheckResult(true, null, NotAfter: _now.AddDays(-1), ChainValid: false));

        Assert.Equal(SslStatus.Expired, SslStatusEvaluator.Evaluate(snapshot, _now));
    }

    [Theory]
    [InlineData(true, true, 90, SslStatus.Valid)]
    [InlineData(false, true, 90, SslStatus.Invalid)]
    [InlineData(true, false, 90, SslStatus.Invalid)]
    [InlineData(true, true, 10, SslStatus.Warning)]
    public void EvaluatesSslStatus(bool chainValid, bool hostnameMatches, int days, SslStatus expected)
    {
        var snapshot = Snapshot(new SslCheckResult(true, null, NotAfter: _now.AddDays(days), ChainValid: chainValid, HostnameMatches: hostnameMatches));

        Assert.Equal(expected, SslStatusEvaluator.Evaluate(snapshot, _now));
    }

    [Fact]
    public void FailedOrMissingChecksHaveDedicatedStatus()
    {
        Assert.Equal(SslStatus.NotChecked, SslStatusEvaluator.Evaluate(null, _now));
        Assert.Equal(SslStatus.Unreachable, SslStatusEvaluator.Evaluate(Snapshot(SslCheckResult.Failure("timeout")), _now));
    }

    [Fact]
    public void DnsRecordsAreNormalizedAndDiffed()
    {
        var before = DnsRecordSet.Normalize([new("NS", "NS2.Client.ch."), new("A", "192.0.2.1"), new("A", "192.0.2.1")]);
        var after = DnsRecordSet.Normalize([new("A", "192.0.2.2"), new("NS", "ns2.client.ch")]);

        Assert.Equal(["A 192.0.2.1", "NS ns2.client.ch"], before);
        Assert.NotEqual(DnsRecordSet.Fingerprint(before), DnsRecordSet.Fingerprint(after));
        Assert.Equal(["+ A 192.0.2.2", "- A 192.0.2.1"], DnsRecordSet.Diff(before, after));
    }

    private static SslCertificateSnapshot Snapshot(SslCheckResult result)
    {
        var domain = new MonitoredDomain(Guid.NewGuid(), Guid.NewGuid(), "www.client.ch", 443, "client.ch");
        return new SslCertificateSnapshot(domain, _now, result, certificateChanged: false);
    }
}

public sealed class CheckPlannerTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid _account = Guid.NewGuid();

    [Fact]
    public void NeverCheckedDomainIsDueForEveryEnabledKind() =>
        Assert.Equal(CheckKinds.All, CheckPlanner.Plan(new MonitoringSettings(_account), new CheckState(null, null, null, false), _now));

    [Fact]
    public void RecentChecksAreNotDueAndRegistrationWaitsAtLeastADay()
    {
        var settings = new MonitoringSettings(_account);
        settings.Change(60, true, true, true);

        var afterTwoHours = new CheckState(_now.AddHours(-2), _now.AddHours(-2), _now.AddHours(-2), false);
        var mixed = new CheckState(_now.AddMinutes(-30), _now.AddMinutes(-90), _now.AddHours(-5), false);

        Assert.Equal(CheckKinds.Ssl | CheckKinds.Dns, CheckPlanner.Plan(settings, afterTwoHours, _now));
        Assert.Equal(CheckKinds.Dns, CheckPlanner.Plan(settings, mixed, _now));
    }

    [Fact]
    public void DisabledKindsAreSkippedEvenWhenRequested()
    {
        var settings = new MonitoringSettings(_account);
        settings.Change(60, true, false, false);

        Assert.Equal(CheckKinds.Ssl, CheckPlanner.Plan(settings, new CheckState(_now, _now, _now, true), _now));
        Assert.Equal(CheckKinds.None, CheckPlanner.Plan(settings, new CheckState(_now, null, null, false), _now));
    }

    [Theory]
    [InlineData(14)]
    [InlineData(10081)]
    public void RejectsIntervalsOutsideBounds(int minutes) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new MonitoringSettings(_account).Change(minutes, true, true, true));
}

public sealed class WorkerHeartbeatTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public void WorkerIsAliveForThreeMinutesAfterItsLastCycle(int minutesAgo, bool alive)
    {
        var heartbeat = new WorkerHeartbeat(WorkerHeartbeat.MonitoringName);
        heartbeat.Record(_now.AddMinutes(-minutesAgo), 0, null);

        Assert.Equal(alive, heartbeat.IsAlive(_now, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void LongPollIntervalsExtendTheAliveWindow()
    {
        var heartbeat = new WorkerHeartbeat(WorkerHeartbeat.MonitoringName);
        heartbeat.Record(_now.AddMinutes(-20), 0, null);

        Assert.True(heartbeat.IsAlive(_now, TimeSpan.FromMinutes(10)));
    }
}
