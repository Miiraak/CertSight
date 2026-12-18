namespace CertSight.Core.Monitoring;

/// <summary>When each kind of check of a domain last ran.</summary>
public sealed record CheckState(
    DateTimeOffset? LastSslAt, DateTimeOffset? LastDnsAt, DateTimeOffset? LastRegistrationAt, bool CheckRequested, DateTimeOffset? LastHttpAt = null);

public static class CheckPlanner
{
    /// <summary>Registration data changes rarely and RDAP servers are rate limited: never checked more than once a day.</summary>
    public static readonly TimeSpan MinRegistrationInterval = TimeSpan.FromHours(24);

    /// <summary>Checks due for an enabled domain; a user request forces every enabled kind.</summary>
    public static CheckKinds Plan(MonitoringSettings settings, CheckState state, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(state);

        if (state.CheckRequested)
        {
            return settings.EnabledKinds;
        }

        var kinds = CheckKinds.None;
        if (settings.SslEnabled && IsDue(state.LastSslAt, settings.CheckInterval, now))
        {
            kinds |= CheckKinds.Ssl;
        }

        if (settings.DnsEnabled && IsDue(state.LastDnsAt, settings.CheckInterval, now))
        {
            kinds |= CheckKinds.Dns;
        }

        if (settings.RegistrationEnabled
            && IsDue(state.LastRegistrationAt, settings.CheckInterval > MinRegistrationInterval ? settings.CheckInterval : MinRegistrationInterval, now))
        {
            kinds |= CheckKinds.Registration;
        }

        if (settings.HttpEnabled && IsDue(state.LastHttpAt, settings.CheckInterval, now))
        {
            kinds |= CheckKinds.Http;
        }

        return kinds;
    }

    private static bool IsDue(DateTimeOffset? last, TimeSpan interval, DateTimeOffset now) =>
        last is null || last.Value + interval <= now;
}
