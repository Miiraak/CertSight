namespace CertSight.Core.Monitoring;

/// <summary>
/// State reported by the monitoring Worker, written by the Worker only. It tells the Web application whether automatic
/// checks are running: the Worker beats every few seconds, whatever the length of its check cycles.
/// </summary>
public sealed class WorkerHeartbeat
{
    public const string MonitoringName = "monitoring";
    public const int ErrorMaxLength = 500;
    public const int TextMaxLength = 100;

    /// <summary>A Worker that missed this many beats is considered stopped.</summary>
    public const int MissedBeatsAllowed = 3;

    private static readonly TimeSpan _minimumTolerance = TimeSpan.FromSeconds(30);

    private WorkerHeartbeat()
    {
    }

    public WorkerHeartbeat(string name)
    {
        Name = name;
    }

    public string Name { get; private set; } = null!;

    /// <summary>When the current Worker process started.</summary>
    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>Last sign of life: updated at every beat, also while a cycle is running.</summary>
    public DateTimeOffset LastSeenAt { get; private set; }

    public int BeatIntervalSeconds { get; private set; } = 10;

    public int PollIntervalSeconds { get; private set; } = 60;

    public bool IsBusy { get; private set; }

    public string? Host { get; private set; }

    public string? Version { get; private set; }

    /// <summary>End of the last check cycle; <see langword="null"/> until the first cycle of this process ended.</summary>
    public DateTimeOffset? LastCycleAt { get; private set; }

    public int LastCycleChecks { get; private set; }

    public int LastCycleDurationMs { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset? LastPruneAt { get; private set; }

    public int LastPruneDeleted { get; private set; }

    public void Start(DateTimeOffset now, string host, string version, TimeSpan beatInterval, TimeSpan pollInterval)
    {
        StartedAt = now;
        LastSeenAt = now;
        IsBusy = false;
        LastCycleAt = null;
        LastCycleChecks = 0;
        LastCycleDurationMs = 0;
        LastError = null;
        Host = Truncate(host, TextMaxLength);
        Version = Truncate(version, TextMaxLength);
        BeatIntervalSeconds = Math.Max(1, (int)beatInterval.TotalSeconds);
        PollIntervalSeconds = Math.Max(1, (int)pollInterval.TotalSeconds);
    }

    public void Beat(DateTimeOffset now, bool busy)
    {
        LastSeenAt = now;
        IsBusy = busy;
    }

    public void RecordCycle(DateTimeOffset now, int checks, TimeSpan duration, string? error)
    {
        LastCycleAt = now;
        LastCycleChecks = checks;
        LastCycleDurationMs = (int)Math.Min(duration.TotalMilliseconds, int.MaxValue);
        LastError = Truncate(error, ErrorMaxLength);
    }

    public void RecordPrune(DateTimeOffset now, int deleted)
    {
        LastPruneAt = now;
        LastPruneDeleted = deleted;
    }

    /// <summary>The Worker is running while its last beat is recent (three beat intervals, at least thirty seconds).</summary>
    public bool IsAlive(DateTimeOffset now)
    {
        var tolerance = TimeSpan.FromSeconds(BeatIntervalSeconds * MissedBeatsAllowed);
        return now - LastSeenAt <= (tolerance > _minimumTolerance ? tolerance : _minimumTolerance);
    }

    private static string? Truncate(string? value, int maxLength) =>
        value is not null && value.Length > maxLength ? value[..maxLength] : value;
}
