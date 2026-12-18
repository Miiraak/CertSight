namespace CertSight.Core.Monitoring;

/// <summary>
/// Thresholds of the alerts of an MSP account (<see cref="MonitoringSettings"/>): days before an expiration raises an information,
/// a warning and a critical alert, and consecutive failed checks before a failure alert. A domain can override the failure count.
/// Status badges keep the fixed 30, 14 and 7 day steps of <see cref="ExpirationEvaluator"/>.
/// </summary>
public sealed record AlertThresholds(
    int NoticeDays = ExpirationEvaluator.NoticeDays,
    int WarningDays = ExpirationEvaluator.WarningDays,
    int CriticalDays = ExpirationEvaluator.CriticalDays,
    int FailureThreshold = AlertEvaluator.RepeatedFailureThreshold)
{
    public const int MaxDays = 365;
    public const int MaxFailureThreshold = 20;

    public static AlertThresholds Default { get; } = new();

    /// <summary>1 ≤ critical &lt; warning &lt; notice ≤ 365 days, and 1 to 20 failures.</summary>
    public bool IsValid =>
        CriticalDays >= 1 && CriticalDays < WarningDays && WarningDays < NoticeDays && NoticeDays <= MaxDays
        && FailureThreshold is >= 1 and <= MaxFailureThreshold;

    public ExpirationSeverity Evaluate(DateTimeOffset expiresAt, DateTimeOffset now)
    {
        var remaining = expiresAt - now;
        return remaining <= TimeSpan.Zero ? ExpirationSeverity.Expired
            : remaining <= TimeSpan.FromDays(CriticalDays) ? ExpirationSeverity.Critical
            : remaining <= TimeSpan.FromDays(WarningDays) ? ExpirationSeverity.Warning
            : remaining <= TimeSpan.FromDays(NoticeDays) ? ExpirationSeverity.Notice
            : ExpirationSeverity.Valid;
    }
}
