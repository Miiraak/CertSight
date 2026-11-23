namespace CertSight.Core.Monitoring;

/// <summary>Last cycle of the monitoring Worker: tells the Web application whether automatic checks are running.</summary>
public sealed class WorkerHeartbeat
{
    public const string MonitoringName = "monitoring";
    public const int ErrorMaxLength = 500;

    private WorkerHeartbeat()
    {
    }

    public WorkerHeartbeat(string name)
    {
        Name = name;
    }

    public string Name { get; private set; } = null!;

    public DateTimeOffset LastCycleAt { get; private set; }

    public int LastCycleChecks { get; private set; }

    public string? LastError { get; private set; }

    public void Record(DateTimeOffset now, int checks, string? error)
    {
        LastCycleAt = now;
        LastCycleChecks = checks;
        LastError = error is { Length: > ErrorMaxLength } ? error[..ErrorMaxLength] : error;
    }

    /// <summary>The Worker is considered running while its last cycle is recent (three polling intervals, at least three minutes).</summary>
    public bool IsAlive(DateTimeOffset now, TimeSpan pollInterval) =>
        now - LastCycleAt <= TimeSpan.FromTicks(Math.Max(pollInterval.Ticks * 3, TimeSpan.FromMinutes(3).Ticks));
}
