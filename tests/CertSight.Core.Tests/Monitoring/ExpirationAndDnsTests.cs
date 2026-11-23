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

public sealed class AlertTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly MonitoredDomain _domain = new(Guid.CreateVersion7(), Guid.CreateVersion7(), "www.a.example", 443, "a.example");

    private static SslCertificateSnapshot Ssl(DateTimeOffset notAfter, bool chainValid = true, bool hostnameMatches = true, bool changed = false) =>
        new(_domain, _now, new SslCheckResult(true, null, "CN=a", "CN=ca", notAfter.AddDays(-90), notAfter, "T", [], chainValid, "UntrustedRoot", hostnameMatches), changed);

    private static SslCertificateSnapshot SslFailure() => new(_domain, _now, SslCheckResult.Failure("refusé"), false);

    [Theory]
    [InlineData(60, null)]
    [InlineData(20, AlertSeverity.Info)]
    [InlineData(10, AlertSeverity.Warning)]
    [InlineData(5, AlertSeverity.Critical)]
    [InlineData(-1, AlertSeverity.Critical)]
    public void CertificateExpirationMapsToAlertSeverity(int days, AlertSeverity? expected)
    {
        var conditions = AlertEvaluator.Evaluate(new(Ssl(_now.AddDays(days)), null, null, 0, 0), _now);

        Assert.Equal(expected, conditions.SingleOrDefault(c => c.Type == AlertType.SslExpiration)?.Severity);
    }

    [Fact]
    public void InvalidChainHostnameAndChangedCertificateAreReported()
    {
        var conditions = AlertEvaluator.Evaluate(new(Ssl(_now.AddDays(60), chainValid: false, hostnameMatches: false, changed: true), null, null, 0, 0), _now);

        Assert.Equal([AlertType.SslInvalid, AlertType.SslChanged], conditions.Select(c => c.Type));
        Assert.Contains("non fiable", conditions[0].Message, StringComparison.Ordinal);
        Assert.Contains("non couvert", conditions[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownRegistrationExpiryRaisesNothing()
    {
        var registration = new DomainRegistrationSnapshot(_domain, _now, new(true, null, "Registrar", null, null, []));

        Assert.Empty(AlertEvaluator.Evaluate(new(null, null, registration, 0, 0), _now));
    }

    [Fact]
    public void RepeatedFailuresNeedTheThreshold()
    {
        Assert.Empty(AlertEvaluator.Evaluate(new(SslFailure(), null, null, 2, 0), _now));

        var condition = Assert.Single(AlertEvaluator.Evaluate(new(SslFailure(), null, null, 3, 0), _now));
        Assert.Equal(AlertType.RepeatedFailures, condition.Type);
    }

    [Fact]
    public void AcknowledgedAlertReopensOnlyWhenItEscalates()
    {
        var alert = new Alert(_domain, new(AlertType.SslExpiration, AlertSeverity.Warning, "10 j"), _now);
        alert.Acknowledge(_now);

        Assert.False(alert.Observe(new(AlertType.SslExpiration, AlertSeverity.Warning, "9 j"), _now.AddDays(1)));
        Assert.Equal(AlertState.Acknowledged, alert.State);
        Assert.True(alert.Observe(new(AlertType.SslExpiration, AlertSeverity.Critical, "6 j"), _now.AddDays(4)));
        Assert.Equal(AlertState.Open, alert.State);
        Assert.Null(alert.AcknowledgedAt);
    }
}
