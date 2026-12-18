using System.Globalization;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Monitoring;

public sealed record AlertListItem(
    Guid Id,
    Guid DomainId,
    string Hostname,
    string OrganizationName,
    AlertType Type,
    AlertSeverity Severity,
    AlertState State,
    string Message,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset? ResolvedAt,
    Guid OrganizationId);

/// <summary>Alerts of the current tenant: reconciled after each check, listed and handled by operators.</summary>
public sealed partial class AlertService(CertSightDbContext dbContext, TimeProvider timeProvider, ILogger<AlertService> logger)
{
    /// <summary>Raises, escalates or resolves the alerts of a domain from its latest results. Saves the changes.</summary>
    public async Task EvaluateAsync(MonitoredDomain domain, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domain);
        var now = timeProvider.GetUtcNow();
        var settings = await dbContext.MonitoringSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.MspAccountId == domain.MspAccountId, cancellationToken);
        var thresholds = domain.Thresholds(settings?.Thresholds ?? AlertThresholds.Default);
        var signals = await LoadSignalsAsync(domain, settings?.HttpEnabled == true, thresholds.FailureThreshold, cancellationToken);
        var conditions = AlertEvaluator.Evaluate(signals, now, thresholds).ToDictionary(c => c.Type);
        var open = await dbContext.Alerts
            .Where(a => a.MonitoredDomainId == domain.Id && a.State != AlertState.Resolved)
            .ToDictionaryAsync(a => a.Type, cancellationToken);
        var changes = new List<Action>();
        var notifications = new List<(Alert Alert, bool Escalated)>();

        foreach (var (type, condition) in conditions)
        {
            if (open.TryGetValue(type, out var alert))
            {
                if (alert.Observe(condition, now))
                {
                    changes.Add(() => LogEscalated(logger, alert.Id, alert.Type, alert.Severity, domain.Id, domain.MspAccountId));
                    notifications.Add((alert, true));
                }
            }
            else
            {
                var raised = new Alert(domain, condition, now);
                dbContext.Alerts.Add(raised);
                changes.Add(() => LogRaised(logger, raised.Id, raised.Type, raised.Severity, domain.Id, domain.MspAccountId));
                notifications.Add((raised, false));
            }
        }

        foreach (var alert in open.Values.Where(a => !conditions.ContainsKey(a.Type)))
        {
            alert.Resolve(now);
            changes.Add(() => LogResolved(logger, alert.Id, alert.Type, "condition cleared", domain.Id, domain.MspAccountId));
        }

        var notificationsEnabled = notifications.Count > 0
            && !await dbContext.MonitoringSettings.AnyAsync(s => s.NotificationsEnabledOverride == false, cancellationToken)
            && await dbContext.SmtpSettings.AnyAsync(cancellationToken);
        if (notificationsEnabled)
        {
            var organization = await dbContext.Organizations.SingleAsync(o => o.Id == domain.OrganizationId, cancellationToken);
            foreach (var (alert, escalated) in notifications)
            {
                var severity = alert.Severity switch
                {
                    AlertSeverity.Info => "Information",
                    AlertSeverity.Warning => "Avertissement",
                    AlertSeverity.Critical => "Critique",
                    _ => throw new InvalidOperationException("Unsupported alert severity."),
                };
                var subject = escalated
                    ? $"CertSight : escalade d'une alerte ({severity.ToLowerInvariant()}) sur {domain.Hostname}"
                    : $"CertSight : nouvelle alerte ({severity.ToLowerInvariant()}) sur {domain.Hostname}";
                if (subject.Length > NotificationMessage.SubjectMaxLength)
                {
                    subject = string.Concat(subject.AsSpan(0, NotificationMessage.SubjectMaxLength - 1), "…");
                }

                var body = $"""
                    {(escalated ? "La gravité d'une alerte existante a augmenté." : "Une nouvelle alerte a été ouverte.")}

                    Organisation : {organization.Name}
                    Domaine : {domain.Hostname}
                    Gravité : {severity}
                    Détectée le : {alert.FirstSeenAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC

                    {alert.Message}

                    --
                    Message automatique envoyé par CertSight. Consultez la page Alertes pour la prendre en charge.
                    """;
                foreach (var recipient in organization.NotificationRecipients)
                {
                    dbContext.NotificationMessages.Add(new NotificationMessage(domain.MspAccountId, organization.Id, recipient, subject, body, now));
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        changes.ForEach(log => log());
    }

    public Task<QueryPage<AlertListItem>> ListPageAsync(
        AlertState? state, int page, int pageSize, Guid? organizationId, CancellationToken cancellationToken) =>
        QueryPage<AlertListItem>.LoadAsync(ListQuery(state, organizationId), page, pageSize, cancellationToken);

    public Task<List<AlertListItem>> ListLatestAsync(int limit, Guid? organizationId, CancellationToken cancellationToken) =>
        ListQuery(null, organizationId).Take(limit).ToListAsync(cancellationToken);

    public IAsyncEnumerable<AlertListItem> ExportAsync(Guid? organizationId) =>
        ListQuery(null, organizationId, includeResolved: true).AsAsyncEnumerable();

    private IQueryable<AlertListItem> ListQuery(AlertState? state, Guid? organizationId, bool includeResolved = false)
    {
        var query = dbContext.Alerts.AsNoTracking()
            .Where(a => state == null ? includeResolved || a.State != AlertState.Resolved : a.State == state);
        return from a in query
               join d in dbContext.MonitoredDomains on a.MonitoredDomainId equals d.Id
               join o in dbContext.Organizations on d.OrganizationId equals o.Id
               where organizationId == null || d.OrganizationId == organizationId
               orderby a.Severity == AlertSeverity.Critical descending, a.Severity == AlertSeverity.Warning descending,
                   a.LastSeenAt descending, a.Id
               select new AlertListItem(
                   a.Id, d.Id, d.Hostname, o.Name, a.Type, a.Severity, a.State, a.Message, a.FirstSeenAt, a.LastSeenAt, a.ResolvedAt, o.Id);
    }

    public Task<int> CountOpenAsync(CancellationToken cancellationToken, Guid? organizationId = null) =>
        dbContext.Alerts.CountAsync(a => a.State == AlertState.Open
            && (organizationId == null || dbContext.MonitoredDomains.Any(d => d.Id == a.MonitoredDomainId && d.OrganizationId == organizationId)),
            cancellationToken);

    /// <returns><see langword="false"/> if the alert is not visible to the current tenant.</returns>
    public async Task<bool> AcknowledgeAsync(Guid id, CancellationToken cancellationToken)
    {
        var alert = await dbContext.Alerts.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (alert is null)
        {
            return false;
        }

        alert.Acknowledge(timeProvider.GetUtcNow());
        await dbContext.SaveChangesAsync(cancellationToken);
        LogAcknowledged(logger, alert.Id, alert.MonitoredDomainId, alert.MspAccountId);
        return true;
    }

    /// <summary>Manual resolution; the alert is raised again by the next check if its condition still holds.</summary>
    public async Task<bool> ResolveAsync(Guid id, CancellationToken cancellationToken)
    {
        var alert = await dbContext.Alerts.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (alert is null)
        {
            return false;
        }

        alert.Resolve(timeProvider.GetUtcNow());
        await dbContext.SaveChangesAsync(cancellationToken);
        LogResolved(logger, alert.Id, alert.Type, "resolved by an operator", alert.MonitoredDomainId, alert.MspAccountId);
        return true;
    }

    private async Task<DomainSignals> LoadSignalsAsync(
        MonitoredDomain domain, bool accountHttpEnabled, int take, CancellationToken cancellationToken)
    {
        var domainId = domain.Id;
        var ssl = await dbContext.SslCertificateSnapshots.AsNoTracking()
            .Where(s => s.MonitoredDomainId == domainId).OrderByDescending(s => s.CheckedAt).Take(take).ToListAsync(cancellationToken);
        var dns = await dbContext.DnsRecordSnapshots.AsNoTracking()
            .Where(s => s.MonitoredDomainId == domainId).OrderByDescending(s => s.CheckedAt).Take(take).ToListAsync(cancellationToken);
        var registration = await dbContext.DomainRegistrationSnapshots.AsNoTracking()
            .Where(s => s.MonitoredDomainId == domainId).OrderByDescending(s => s.CheckedAt).FirstOrDefaultAsync(cancellationToken);
        // Results of a website check that no longer runs (disabled, excluded, other port or STARTTLS) must not keep alerts open.
        var http = domain.HttpApplies && accountHttpEnabled
            ? await dbContext.HttpCheckSnapshots.AsNoTracking()
                .Where(s => s.MonitoredDomainId == domainId).OrderByDescending(s => s.CheckedAt)
                .Take(Math.Max(take, HttpAnalysis.BaselineSamples + 1)).ToListAsync(cancellationToken)
            : [];
        var baseline = HttpAnalysis.Baseline(http.Skip(1).Where(s => s.Succeeded && s.ResponseTimeMs is not null).Select(s => s.ResponseTimeMs!.Value));

        return new DomainSignals(
            ssl.FirstOrDefault(), dns.FirstOrDefault(), registration,
            ssl.TakeWhile(s => !s.Succeeded).Count(), dns.TakeWhile(s => !s.Succeeded).Count(),
            http.FirstOrDefault(), http.TakeWhile(s => !s.Succeeded).Count(), baseline);
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Alert {AlertId} raised: {Type} ({Severity}) on domain {DomainId} in MSP account {MspAccountId}.")]
    private static partial void LogRaised(
        ILogger logger, Guid alertId, AlertType type, AlertSeverity severity, Guid domainId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Alert {AlertId} escalated: {Type} ({Severity}) on domain {DomainId} in MSP account {MspAccountId}.")]
    private static partial void LogEscalated(
        ILogger logger, Guid alertId, AlertType type, AlertSeverity severity, Guid domainId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Alert {AlertId} ({Type}) {Reason} on domain {DomainId} in MSP account {MspAccountId}.")]
    private static partial void LogResolved(
        ILogger logger, Guid alertId, AlertType type, string reason, Guid domainId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Alert {AlertId} acknowledged on domain {DomainId} in MSP account {MspAccountId}.")]
    private static partial void LogAcknowledged(ILogger logger, Guid alertId, Guid domainId, Guid mspAccountId);
}
