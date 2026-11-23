using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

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
    DateTimeOffset? ResolvedAt);

/// <summary>Alerts of the current tenant: reconciled after each check, listed and handled by operators.</summary>
public sealed class AlertService(CertSightDbContext dbContext, TimeProvider timeProvider)
{
    /// <summary>Raises, escalates or resolves the alerts of a domain from its latest results. Saves the changes.</summary>
    public async Task EvaluateAsync(MonitoredDomain domain, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domain);
        var now = timeProvider.GetUtcNow();
        var conditions = AlertEvaluator.Evaluate(await LoadSignalsAsync(domain.Id, cancellationToken), now)
            .ToDictionary(c => c.Type);
        var open = await dbContext.Alerts
            .Where(a => a.MonitoredDomainId == domain.Id && a.State != AlertState.Resolved)
            .ToDictionaryAsync(a => a.Type, cancellationToken);

        foreach (var (type, condition) in conditions)
        {
            if (open.TryGetValue(type, out var alert))
            {
                alert.Observe(condition, now);
            }
            else
            {
                dbContext.Alerts.Add(new Alert(domain, condition, now));
            }
        }

        foreach (var alert in open.Values.Where(a => !conditions.ContainsKey(a.Type)))
        {
            alert.Resolve(now);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<List<AlertListItem>> ListAsync(AlertState? state, bool unresolvedOnly, CancellationToken cancellationToken)
    {
        var query = dbContext.Alerts.AsQueryable();
        if (state is { } s)
        {
            query = query.Where(a => a.State == s);
        }
        else if (unresolvedOnly)
        {
            query = query.Where(a => a.State != AlertState.Resolved);
        }

        return await (from a in query
                      join d in dbContext.MonitoredDomains on a.MonitoredDomainId equals d.Id
                      join o in dbContext.Organizations on d.OrganizationId equals o.Id
                      orderby a.State == AlertState.Resolved, a.Severity descending, a.LastSeenAt descending
                      select new AlertListItem(
                          a.Id, d.Id, d.Hostname, o.Name, a.Type, a.Severity, a.State, a.Message, a.FirstSeenAt, a.LastSeenAt, a.ResolvedAt))
            .Take(200)
            .ToListAsync(cancellationToken);
    }

    public Task<int> CountOpenAsync(CancellationToken cancellationToken) =>
        dbContext.Alerts.CountAsync(a => a.State == AlertState.Open, cancellationToken);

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
        return true;
    }

    private async Task<DomainSignals> LoadSignalsAsync(Guid domainId, CancellationToken cancellationToken)
    {
        var take = AlertEvaluator.RepeatedFailureThreshold;
        var ssl = await dbContext.SslCertificateSnapshots.AsNoTracking()
            .Where(s => s.MonitoredDomainId == domainId).OrderByDescending(s => s.CheckedAt).Take(take).ToListAsync(cancellationToken);
        var dns = await dbContext.DnsRecordSnapshots.AsNoTracking()
            .Where(s => s.MonitoredDomainId == domainId).OrderByDescending(s => s.CheckedAt).Take(take).ToListAsync(cancellationToken);
        var registration = await dbContext.DomainRegistrationSnapshots.AsNoTracking()
            .Where(s => s.MonitoredDomainId == domainId).OrderByDescending(s => s.CheckedAt).FirstOrDefaultAsync(cancellationToken);

        return new DomainSignals(
            ssl.FirstOrDefault(), dns.FirstOrDefault(), registration,
            ssl.TakeWhile(s => !s.Succeeded).Count(), dns.TakeWhile(s => !s.Succeeded).Count());
    }
}
