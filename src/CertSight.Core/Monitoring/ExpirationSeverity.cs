namespace CertSight.Core.Monitoring;

public enum ExpirationSeverity
{
    Valid,

    /// <summary>Expires within 30 days.</summary>
    Notice,

    /// <summary>Expires within 14 days.</summary>
    Warning,

    /// <summary>Expires within 7 days.</summary>
    Critical,

    Expired,
}

public static class ExpirationEvaluator
{
    public const int CriticalDays = 7;
    public const int WarningDays = 14;
    public const int NoticeDays = 30;

    public static ExpirationSeverity Evaluate(DateTimeOffset notAfter, DateTimeOffset now)
    {
        var remaining = notAfter - now;
        return remaining <= TimeSpan.Zero ? ExpirationSeverity.Expired
            : remaining <= TimeSpan.FromDays(CriticalDays) ? ExpirationSeverity.Critical
            : remaining <= TimeSpan.FromDays(WarningDays) ? ExpirationSeverity.Warning
            : remaining <= TimeSpan.FromDays(NoticeDays) ? ExpirationSeverity.Notice
            : ExpirationSeverity.Valid;
    }

    /// <summary>Whole days left, rounded down; negative once expired.</summary>
    public static int DaysRemaining(DateTimeOffset notAfter, DateTimeOffset now) =>
        (int)Math.Floor((notAfter - now).TotalDays);
}
