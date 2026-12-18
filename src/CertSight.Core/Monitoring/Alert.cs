using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public enum AlertType
{
    SslExpiration,
    SslInvalid,
    SslChanged,
    DnsChanged,
    DomainExpiration,
    RepeatedFailures,
    SslWeakConfiguration,
    SslIntermediateExpiration,
    SslIssuerChanged,
    SslEndpointMismatch,
    DnsMailSecurity,
    DnsCaaMismatch,
    DnsDanglingCname,
    DnsDelegation,
    DnssecBroken,
    DomainStatusCritical,
    DomainRegistrarChanged,
    DomainNameServersChanged,
    DomainTransferUnlocked,
    HttpUnavailable,
    HttpSlowResponse,
    HttpSecurityHeaderRemoved,
    HttpContentMismatch,
}

/// <summary>Ordered from least to most severe.</summary>
public enum AlertSeverity
{
    Info,
    Warning,
    Critical,
}

public enum AlertState
{
    Open,
    Acknowledged,
    Resolved,
}

/// <summary>
/// One alert per domain and type while it is unresolved (unique partial index). It escalates when its condition worsens
/// and resolves itself when the condition disappears.
/// </summary>
public sealed class Alert : ITenantOwned
{
    public const int MessageMaxLength = 500;

    private Alert()
    {
        Message = "";
    }

    public Alert(MonitoredDomain domain, AlertCondition condition, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(condition);

        Id = Guid.CreateVersion7();
        MspAccountId = domain.MspAccountId;
        MonitoredDomainId = domain.Id;
        Type = condition.Type;
        Severity = condition.Severity;
        Message = Truncate(condition.Message);
        State = AlertState.Open;
        FirstSeenAt = now;
        LastSeenAt = now;
    }

    public Guid Id { get; private set; }

    public Guid MspAccountId { get; private set; }

    public Guid MonitoredDomainId { get; private set; }

    public AlertType Type { get; private set; }

    public AlertSeverity Severity { get; private set; }

    public AlertState State { get; private set; }

    public string Message { get; private set; }

    public DateTimeOffset FirstSeenAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset? AcknowledgedAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public bool IsResolved => State == AlertState.Resolved;

    /// <summary>The condition still holds. A higher severity escalates the alert and reopens it if it was acknowledged.</summary>
    /// <returns><see langword="true"/> if the severity increased.</returns>
    public bool Observe(AlertCondition condition, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(condition);
        if (IsResolved)
        {
            throw new InvalidOperationException("A resolved alert cannot be observed again; raise a new one.");
        }

        var escalated = condition.Severity > Severity;
        Severity = condition.Severity;
        Message = Truncate(condition.Message);
        LastSeenAt = now;
        if (escalated && State == AlertState.Acknowledged)
        {
            State = AlertState.Open;
            AcknowledgedAt = null;
        }

        return escalated;
    }

    public void Acknowledge(DateTimeOffset now)
    {
        if (State != AlertState.Open)
        {
            return;
        }

        State = AlertState.Acknowledged;
        AcknowledgedAt = now;
    }

    public void Resolve(DateTimeOffset now)
    {
        if (IsResolved)
        {
            return;
        }

        State = AlertState.Resolved;
        ResolvedAt = now;
    }

    private static string Truncate(string value) => value.Length > MessageMaxLength ? value[..MessageMaxLength] : value;
}

public sealed record AlertCondition(AlertType Type, AlertSeverity Severity, string Message);
