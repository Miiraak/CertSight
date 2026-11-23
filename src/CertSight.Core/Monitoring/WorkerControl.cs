namespace CertSight.Core.Monitoring;

/// <summary>
/// Orders given to the monitoring Worker by a server administrator; written by the Web application, read by the Worker.
/// Each request is a timestamp: the Worker acts when the value differs from the one it already handled, which does not
/// depend on the clocks of the two hosts.
/// </summary>
public sealed class WorkerControl
{
    private WorkerControl()
    {
    }

    public WorkerControl(string name)
    {
        Name = name;
    }

    public string Name { get; private set; } = null!;

    /// <summary>While set, the Worker does not start any check cycle.</summary>
    public DateTimeOffset? PausedAt { get; private set; }

    public DateTimeOffset? RestartRequestedAt { get; private set; }

    public DateTimeOffset? CycleRequestedAt { get; private set; }

    public DateTimeOffset? PruneRequestedAt { get; private set; }

    public bool IsPaused => PausedAt is not null;

    public void Pause(DateTimeOffset now) => PausedAt ??= now;

    public void Resume() => PausedAt = null;

    public void RequestRestart(DateTimeOffset now) => RestartRequestedAt = now;

    public void RequestCycle(DateTimeOffset now) => CycleRequestedAt = now;

    public void RequestPrune(DateTimeOffset now) => PruneRequestedAt = now;
}
