using CertSight.Core.Monitoring;

namespace CertSight.Core.Tests.Monitoring;

public sealed class DomainMonitorTests
{
    [Theory]
    [InlineData(CheckKinds.None)]
    [InlineData(CheckKinds.All)]
    [InlineData((CheckKinds)16)]
    public void RejectsAnythingOtherThanOneSupportedKind(CheckKinds kind)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(kind, 360));
    }

    [Theory]
    [InlineData(14)]
    [InlineData(10081)]
    public void RejectsIntervalsOutsideSupportedRange(int minutes)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(CheckKinds.Ssl, minutes));
        var monitor = Create(CheckKinds.Ssl, 360);
        Assert.Throws<ArgumentOutOfRangeException>(() => monitor.ChangeInterval(minutes));
        Assert.Equal(360, monitor.IntervalMinutes);
    }

    [Fact]
    public void SchedulingAndLeaseUseUtcAndCanBeCleared()
    {
        var monitor = Create(CheckKinds.Dns, 360);
        var time = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.FromHours(2));
        var leaseId = Guid.NewGuid();

        monitor.Disable();
        monitor.ChangeInterval(15);
        monitor.ScheduleAt(time);
        monitor.SetLease(leaseId, time.AddMinutes(5));

        Assert.False(monitor.IsEnabled);
        Assert.Equal(15, monitor.IntervalMinutes);
        Assert.Equal(time.ToUniversalTime(), monitor.NextRunAt);
        Assert.Equal(leaseId, monitor.LeaseId);
        Assert.Equal(time.AddMinutes(5).ToUniversalTime(), monitor.LeaseExpiresAt);
        Assert.Throws<ArgumentException>(() => monitor.SetLease(Guid.Empty, time));

        monitor.Enable();
        monitor.ClearLease();
        Assert.True(monitor.IsEnabled);
        Assert.Null(monitor.LeaseId);
        Assert.Null(monitor.LeaseExpiresAt);
    }

    private static DomainMonitor Create(CheckKinds kind, int minutes) =>
        new(Guid.NewGuid(), Guid.NewGuid(), kind, minutes, DateTimeOffset.UtcNow);
}
