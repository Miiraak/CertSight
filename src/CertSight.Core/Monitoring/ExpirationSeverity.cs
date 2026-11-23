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
    public static ExpirationSeverity Evaluate(DateTimeOffset notAfter, DateTimeOffset now)
    {
        var remaining = notAfter - now;
        return remaining <= TimeSpan.Zero ? ExpirationSeverity.Expired
            : remaining <= TimeSpan.FromDays(7) ? ExpirationSeverity.Critical
            : remaining <= TimeSpan.FromDays(14) ? ExpirationSeverity.Warning
            : remaining <= TimeSpan.FromDays(30) ? ExpirationSeverity.Notice
            : ExpirationSeverity.Valid;
    }

    /// <summary>Whole days left, rounded down; negative once expired.</summary>
    public static int DaysRemaining(DateTimeOffset notAfter, DateTimeOffset now) =>
        (int)Math.Floor((notAfter - now).TotalDays);
}
