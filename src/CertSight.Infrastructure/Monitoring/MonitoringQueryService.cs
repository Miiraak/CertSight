using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Monitoring;

public sealed record DomainMonitoringDetail(
    DomainListItem Domain,
    SslCertificateSnapshot? LatestSsl,
    IReadOnlyList<SslCertificateSnapshot> SslHistory,
    IReadOnlyList<DnsRecordSnapshot> DnsHistory,
    IReadOnlyList<DomainRegistrationSnapshot> RegistrationHistory,
    bool CheckPending);

public sealed record DashboardRegistration(
    Guid DomainId, string RegistrableDomain, string OrganizationName, DateTimeOffset ExpiresAt, int DaysRemaining, ExpirationSeverity Severity,
    Guid OrganizationId);

public sealed record DashboardDomain(
    Guid DomainId, string Hostname, int Port, string OrganizationName, SslStatus Status, DateTimeOffset? NotAfter, int? DaysRemaining,
    Guid OrganizationId);

public sealed record DashboardCheck(Guid DomainId, string Hostname, DateTimeOffset CheckedAt, SslStatus Status);

public sealed record DashboardDnsChange(Guid DomainId, string Hostname, DateTimeOffset CheckedAt, IReadOnlyList<string> Changes);

public sealed record DomainListMonitoringResults(
    Dictionary<Guid, SslCertificateSnapshot> LatestSsl,
    Dictionary<Guid, DomainRegistrationSnapshot> LatestRegistration);

public sealed record Dashboard(
    int OrganizationCount,
    int DomainCount,
    IReadOnlyDictionary<SslStatus, int> StatusCounts,
    IReadOnlyList<DashboardDomain> NeedingAttention,
    IReadOnlyList<DashboardCheck> LatestChecks,
    IReadOnlyList<DashboardDnsChange> LatestDnsChanges,
    IReadOnlyList<DashboardRegistration> RegistrationsExpiring,
    int PendingChecks,
    int OpenAlerts,
    IReadOnlyList<AlertListItem> LatestAlerts);

/// <summary>Monitoring results of the current tenant (tenant query filters apply).</summary>
public sealed class MonitoringQueryService(CertSightDbContext dbContext, DomainService domains, AlertService alerts, TimeProvider timeProvider)
{
    private const int HistorySize = 20;
    private const int DashboardListSize = 10;

    public async Task<DomainListMonitoringResults> LatestForDomainsAsync(
        IReadOnlyCollection<Guid> domainIds, CancellationToken cancellationToken)
    {
        if (domainIds.Count == 0)
        {
            return new DomainListMonitoringResults([], []);
        }

        var latestSsl = await dbContext.SslCertificateSnapshots
            .AsNoTracking()
            .Where(s => domainIds.Contains(s.MonitoredDomainId))
            .Where(s => s.CheckedAt == dbContext.SslCertificateSnapshots
                .Where(x => x.MonitoredDomainId == s.MonitoredDomainId)
                .Max(x => x.CheckedAt))
            .ToListAsync(cancellationToken);
        var latestRegistration = await dbContext.DomainRegistrationSnapshots
            .AsNoTracking()
            .Where(s => domainIds.Contains(s.MonitoredDomainId))
            .Where(s => s.CheckedAt == dbContext.DomainRegistrationSnapshots
                .Where(x => x.MonitoredDomainId == s.MonitoredDomainId)
                .Max(x => x.CheckedAt))
            .ToListAsync(cancellationToken);

        return new DomainListMonitoringResults(
            latestSsl.GroupBy(s => s.MonitoredDomainId).ToDictionary(g => g.Key, g => g.First()),
            latestRegistration.GroupBy(s => s.MonitoredDomainId).ToDictionary(g => g.Key, g => g.First()));
    }

    public async Task<Dictionary<Guid, SslCertificateSnapshot>> LatestSslAsync(CancellationToken cancellationToken, Guid? organizationId = null)
    {
        var snapshots = await dbContext.SslCertificateSnapshots
            .Where(s => organizationId == null || dbContext.MonitoredDomains.Any(
                d => d.Id == s.MonitoredDomainId && d.OrganizationId == organizationId))
            .Where(s => s.CheckedAt == dbContext.SslCertificateSnapshots
                .Where(x => x.MonitoredDomainId == s.MonitoredDomainId)
                .Max(x => x.CheckedAt))
            .ToListAsync(cancellationToken);

        return snapshots.GroupBy(s => s.MonitoredDomainId).ToDictionary(g => g.Key, g => g.First());
    }

    public async Task<Dictionary<Guid, DomainRegistrationSnapshot>> LatestRegistrationAsync(
        CancellationToken cancellationToken, Guid? organizationId = null)
    {
        var snapshots = await dbContext.DomainRegistrationSnapshots
            .Where(s => organizationId == null || dbContext.MonitoredDomains.Any(
                d => d.Id == s.MonitoredDomainId && d.OrganizationId == organizationId))
            .Where(s => s.CheckedAt == dbContext.DomainRegistrationSnapshots
                .Where(x => x.MonitoredDomainId == s.MonitoredDomainId)
                .Max(x => x.CheckedAt))
            .ToListAsync(cancellationToken);

        return snapshots.GroupBy(s => s.MonitoredDomainId).ToDictionary(g => g.Key, g => g.First());
    }

    public async Task<DomainMonitoringDetail?> GetDetailAsync(Guid domainId, CancellationToken cancellationToken)
    {
        var domain = await domains.FindAsync(domainId, cancellationToken);
        if (domain is null)
        {
            return null;
        }

        var ssl = await dbContext.SslCertificateSnapshots
            .Where(s => s.MonitoredDomainId == domainId)
            .OrderByDescending(s => s.CheckedAt)
            .Take(HistorySize)
            .ToListAsync(cancellationToken);
        var dns = await dbContext.DnsRecordSnapshots
            .Where(s => s.MonitoredDomainId == domainId)
            .OrderByDescending(s => s.CheckedAt)
            .Take(HistorySize)
            .ToListAsync(cancellationToken);

        var registration = await dbContext.DomainRegistrationSnapshots
            .Where(s => s.MonitoredDomainId == domainId)
            .OrderByDescending(s => s.CheckedAt)
            .Take(HistorySize)
            .ToListAsync(cancellationToken);
        var pending = await dbContext.MonitoredDomains.AnyAsync(d => d.Id == domainId && d.CheckRequestedAt != null, cancellationToken);

        return new DomainMonitoringDetail(domain, ssl.FirstOrDefault(), ssl, dns, registration, pending);
    }

    public async Task<Dashboard> GetDashboardAsync(CancellationToken cancellationToken, Guid? organizationId = null)
    {
        var now = timeProvider.GetUtcNow();
        var organizationCount = await dbContext.Organizations.CountAsync(o => organizationId == null || o.Id == organizationId, cancellationToken);
        var allDomains = await domains.ListAsync(cancellationToken, organizationId);
        var latest = await LatestSslAsync(cancellationToken, organizationId);

        var rows = allDomains
            .Where(d => d.IsEnabled)
            .Select(d =>
            {
                latest.TryGetValue(d.Id, out var snapshot);
                var notAfter = snapshot?.Succeeded == true ? snapshot.NotAfter : null;
                return new DashboardDomain(
                    d.Id, d.Hostname, d.Port, d.OrganizationName, SslStatusEvaluator.Evaluate(snapshot, now), notAfter,
                    notAfter is { } na ? ExpirationEvaluator.DaysRemaining(na, now) : null, d.OrganizationId);
            })
            .ToList();

        var counts = Enum.GetValues<SslStatus>().ToDictionary(s => s, s => rows.Count(r => r.Status == s));
        var needingAttention = rows
            .Where(r => r.Status != SslStatus.Valid)
            .OrderBy(r => r.Status)
            .ThenBy(r => r.NotAfter)
            .Take(DashboardListSize)
            .ToList();

        var hostnames = allDomains.ToDictionary(d => d.Id, d => d.Hostname);
        var latestChecks = latest.Values
            .OrderByDescending(s => s.CheckedAt)
            .Take(DashboardListSize)
            .Select(s => new DashboardCheck(s.MonitoredDomainId, hostnames[s.MonitoredDomainId], s.CheckedAt, SslStatusEvaluator.Evaluate(s, now)))
            .ToList();

        var dnsChanges = (await dbContext.DnsRecordSnapshots
                .Where(s => s.Changes.Length > 0 && (organizationId == null || dbContext.MonitoredDomains.Any(
                    d => d.Id == s.MonitoredDomainId && d.OrganizationId == organizationId)))
                .OrderByDescending(s => s.CheckedAt)
                .Take(DashboardListSize)
                .ToListAsync(cancellationToken))
            .Where(s => hostnames.ContainsKey(s.MonitoredDomainId))
            .Select(s => new DashboardDnsChange(s.MonitoredDomainId, hostnames[s.MonitoredDomainId], s.CheckedAt, s.Changes))
            .ToList();

        var latestRegistrations = await LatestRegistrationAsync(cancellationToken, organizationId);
        var registrations = allDomains
            .Where(d => d.IsEnabled && latestRegistrations.TryGetValue(d.Id, out var r) && r is { Succeeded: true, ExpiresAt: not null })
            .Select(d =>
            {
                var expiresAt = latestRegistrations[d.Id].ExpiresAt!.Value;
                return new DashboardRegistration(
                    d.Id, d.RegistrableDomain, d.OrganizationName, expiresAt,
                    ExpirationEvaluator.DaysRemaining(expiresAt, now), ExpirationEvaluator.Evaluate(expiresAt, now), d.OrganizationId);
            })
            .Where(r => r.Severity != ExpirationSeverity.Valid)
            .OrderBy(r => r.ExpiresAt)
            .Take(DashboardListSize)
            .ToList();
        var pendingChecks = await dbContext.MonitoredDomains.CountAsync(
            d => d.CheckRequestedAt != null && (organizationId == null || d.OrganizationId == organizationId), cancellationToken);

        var openAlerts = await alerts.CountOpenAsync(cancellationToken, organizationId);
        var latestAlerts = (await alerts.ListAsync(null, unresolvedOnly: true, cancellationToken, organizationId)).Take(DashboardListSize).ToList();

        return new Dashboard(
            organizationCount, allDomains.Count, counts, needingAttention, latestChecks, dnsChanges, registrations, pendingChecks, openAlerts, latestAlerts);
    }
}
