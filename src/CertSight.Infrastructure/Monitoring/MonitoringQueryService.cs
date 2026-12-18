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
    bool CheckPending,
    IReadOnlyList<HttpCheckSnapshot> HttpHistory);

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
    Dictionary<Guid, DomainRegistrationSnapshot> LatestRegistration,
    Dictionary<Guid, DnsRecordSnapshot> LatestDns,
    Dictionary<Guid, HttpCheckSnapshot> LatestHttp)
{
    public DomainGrade? Grade(Guid domainId, DateTimeOffset now) => DomainGrader.Grade(
        LatestSsl.GetValueOrDefault(domainId), LatestDns.GetValueOrDefault(domainId),
        LatestRegistration.GetValueOrDefault(domainId), LatestHttp.GetValueOrDefault(domainId), now);
}

public sealed record DomainExportRow(
    string OrganizationName, string Hostname, int Port, bool IsEnabled,
    SslCertificateSnapshot? Ssl, DomainRegistrationSnapshot? Registration, string? DnsError, DateTimeOffset? DnsCheckedAt);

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
    IReadOnlyList<AlertListItem> LatestAlerts,
    IReadOnlyDictionary<char, int> GradeCounts);

/// <summary>Monitoring results of the current tenant (tenant query filters apply).</summary>
public sealed class MonitoringQueryService(CertSightDbContext dbContext, DomainService domains, AlertService alerts, TimeProvider timeProvider)
{
    private const int HistorySize = 20;
    private const int DashboardListSize = 10;

    public IAsyncEnumerable<DomainExportRow> ExportDomainsAsync(Guid? organizationId) =>
        (from domain in dbContext.MonitoredDomains.AsNoTracking()
         join organization in dbContext.Organizations on domain.OrganizationId equals organization.Id
         where organizationId == null || domain.OrganizationId == organizationId
         from ssl in dbContext.SslCertificateSnapshots
             .Where(s => s.MonitoredDomainId == domain.Id)
             .OrderByDescending(s => s.CheckedAt).ThenByDescending(s => s.Id).Take(1).DefaultIfEmpty()
         from registration in dbContext.DomainRegistrationSnapshots
             .Where(s => s.MonitoredDomainId == domain.Id)
             .OrderByDescending(s => s.CheckedAt).ThenByDescending(s => s.Id).Take(1).DefaultIfEmpty()
         from dns in dbContext.DnsRecordSnapshots
             .Where(s => s.MonitoredDomainId == domain.Id)
             .OrderByDescending(s => s.CheckedAt).ThenByDescending(s => s.Id).Take(1)
             .Select(s => new { s.Error, CheckedAt = (DateTimeOffset?)s.CheckedAt }).DefaultIfEmpty()
         orderby organization.Name, domain.Hostname, domain.Port, domain.Id
         select new DomainExportRow(organization.Name, domain.Hostname, domain.Port, domain.IsEnabled, ssl, registration, dns!.Error, dns.CheckedAt))
        .AsAsyncEnumerable();

    public Task<DomainListMonitoringResults> LatestForDomainsAsync(
        IReadOnlyCollection<Guid> domainIds, CancellationToken cancellationToken) =>
        domainIds.Count == 0
            ? Task.FromResult(new DomainListMonitoringResults([], [], [], []))
            : LatestAsync(domainIds, cancellationToken);

    /// <summary>Latest result of each kind for the given domains (one query per kind).</summary>
    private async Task<DomainListMonitoringResults> LatestAsync(IReadOnlyCollection<Guid> domainIds, CancellationToken cancellationToken)
    {
        var latestSsl = await dbContext.SslCertificateSnapshots
            .AsNoTracking()
            .Where(s => domainIds.Contains(s.MonitoredDomainId))
            .Where(s => s.Id == dbContext.SslCertificateSnapshots
                .Where(x => x.MonitoredDomainId == s.MonitoredDomainId)
                .OrderByDescending(x => x.CheckedAt).ThenByDescending(x => x.Id)
                .Select(x => x.Id).First())
            .ToListAsync(cancellationToken);
        var latestRegistration = await dbContext.DomainRegistrationSnapshots
            .AsNoTracking()
            .Where(s => domainIds.Contains(s.MonitoredDomainId))
            .Where(s => s.Id == dbContext.DomainRegistrationSnapshots
                .Where(x => x.MonitoredDomainId == s.MonitoredDomainId)
                .OrderByDescending(x => x.CheckedAt).ThenByDescending(x => x.Id)
                .Select(x => x.Id).First())
            .ToListAsync(cancellationToken);
        var latestDns = await dbContext.DnsRecordSnapshots
            .AsNoTracking()
            .Where(s => domainIds.Contains(s.MonitoredDomainId))
            .Where(s => s.Id == dbContext.DnsRecordSnapshots
                .Where(x => x.MonitoredDomainId == s.MonitoredDomainId)
                .OrderByDescending(x => x.CheckedAt).ThenByDescending(x => x.Id)
                .Select(x => x.Id).First())
            .ToListAsync(cancellationToken);
        var latestHttp = await dbContext.HttpCheckSnapshots
            .AsNoTracking()
            .Where(s => domainIds.Contains(s.MonitoredDomainId))
            .Where(s => s.Id == dbContext.HttpCheckSnapshots
                .Where(x => x.MonitoredDomainId == s.MonitoredDomainId)
                .OrderByDescending(x => x.CheckedAt).ThenByDescending(x => x.Id)
                .Select(x => x.Id).First())
            .ToListAsync(cancellationToken);

        return new DomainListMonitoringResults(
            latestSsl.ToDictionary(s => s.MonitoredDomainId),
            latestRegistration.ToDictionary(s => s.MonitoredDomainId),
            latestDns.ToDictionary(s => s.MonitoredDomainId),
            latestHttp.ToDictionary(s => s.MonitoredDomainId));
    }

    public async Task<DomainMonitoringDetail?> GetDetailAsync(Guid domainId, CancellationToken cancellationToken)
    {
        var domain = await domains.FindAsync(domainId, cancellationToken);
        if (domain is null)
        {
            return null;
        }

        var ssl = await dbContext.SslCertificateSnapshots
            .AsNoTracking()
            .Where(s => s.MonitoredDomainId == domainId)
            .OrderByDescending(s => s.CheckedAt)
            .Take(HistorySize)
            .ToListAsync(cancellationToken);
        var dns = await dbContext.DnsRecordSnapshots
            .AsNoTracking()
            .Where(s => s.MonitoredDomainId == domainId)
            .OrderByDescending(s => s.CheckedAt)
            .Take(HistorySize)
            .ToListAsync(cancellationToken);

        var registration = await dbContext.DomainRegistrationSnapshots
            .AsNoTracking()
            .Where(s => s.MonitoredDomainId == domainId)
            .OrderByDescending(s => s.CheckedAt)
            .Take(HistorySize)
            .ToListAsync(cancellationToken);
        var http = await dbContext.HttpCheckSnapshots
            .AsNoTracking()
            .Where(s => s.MonitoredDomainId == domainId)
            .OrderByDescending(s => s.CheckedAt)
            .Take(HistorySize)
            .ToListAsync(cancellationToken);
        var pending = await dbContext.MonitoredDomains.AnyAsync(d => d.Id == domainId && d.CheckRequestedAt != null, cancellationToken);

        return new DomainMonitoringDetail(domain, ssl.FirstOrDefault(), ssl, dns, registration, pending, http);
    }

    public async Task<Dashboard> GetDashboardAsync(CancellationToken cancellationToken, Guid? organizationId = null)
    {
        var now = timeProvider.GetUtcNow();
        var critical = now.AddDays(ExpirationEvaluator.CriticalDays);
        var warning = now.AddDays(ExpirationEvaluator.WarningDays);
        var notice = now.AddDays(ExpirationEvaluator.NoticeDays);
        var organizationCount = await dbContext.Organizations.CountAsync(o => organizationId == null || o.Id == organizationId, cancellationToken);
        var visible = dbContext.MonitoredDomains.AsNoTracking().Where(d => organizationId == null || d.OrganizationId == organizationId);
        var domainCount = await visible.CountAsync(cancellationToken);
        var sslRows = from domain in visible
                      from snapshot in dbContext.SslCertificateSnapshots.AsNoTracking()
                          .Where(s => s.MonitoredDomainId == domain.Id)
                          .OrderByDescending(s => s.CheckedAt).ThenByDescending(s => s.Id)
                          .Take(1).DefaultIfEmpty()
                      let status = snapshot == null ? SslStatus.NotChecked
                          : !snapshot.Succeeded || snapshot.NotAfter == null ? SslStatus.Unreachable
                          : snapshot.NotAfter <= now ? SslStatus.Expired
                          : !snapshot.ChainValid || !snapshot.HostnameMatches ? SslStatus.Invalid
                          : snapshot.NotAfter <= critical ? SslStatus.Critical
                          : snapshot.NotAfter <= warning ? SslStatus.Warning
                          : snapshot.NotAfter <= notice ? SslStatus.Notice : SslStatus.Valid
                      select new
                      {
                          Domain = domain,
                          Status = status,
                          CheckedAt = (DateTimeOffset?)snapshot.CheckedAt,
                          NotAfter = snapshot.Succeeded ? snapshot.NotAfter : null,
                      };

        var active = sslRows.Where(r => r.Domain.IsEnabled);
        var totals = await active.GroupBy(r => r.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken);
        var counts = Enum.GetValues<SslStatus>().ToDictionary(s => s, s => totals.GetValueOrDefault(s));

        var attentionRows = await (from r in active
                                   join o in dbContext.Organizations on r.Domain.OrganizationId equals o.Id
                                   where r.Status != SslStatus.Valid
                                   orderby r.Status, r.NotAfter, r.Domain.Id
                                   select new { r.Domain.Id, r.Domain.Hostname, r.Domain.Port, o.Name, r.Status, r.NotAfter, OrganizationId = o.Id })
            .Take(DashboardListSize)
            .ToListAsync(cancellationToken);
        var needingAttention = attentionRows.Select(r => new DashboardDomain(
            r.Id, r.Hostname, r.Port, r.Name, r.Status, r.NotAfter,
            r.NotAfter is { } notAfter ? ExpirationEvaluator.DaysRemaining(notAfter, now) : null, r.OrganizationId))
            .ToList();

        var latestChecks = await sslRows.Where(r => r.CheckedAt != null)
            .OrderByDescending(r => r.CheckedAt).ThenBy(r => r.Domain.Id)
            .Take(DashboardListSize)
            .Select(r => new DashboardCheck(r.Domain.Id, r.Domain.Hostname, r.CheckedAt!.Value, r.Status))
            .ToListAsync(cancellationToken);
        var dnsChanges = await (from snapshot in dbContext.DnsRecordSnapshots.AsNoTracking()
                                join domain in visible on snapshot.MonitoredDomainId equals domain.Id
                                where snapshot.Changes.Length > 0
                                orderby snapshot.CheckedAt descending, snapshot.Id descending
                                select new DashboardDnsChange(domain.Id, domain.Hostname, snapshot.CheckedAt, snapshot.Changes))
            .Take(DashboardListSize)
            .ToListAsync(cancellationToken);

        var expiryRows = await (from domain in visible
                                join org in dbContext.Organizations on domain.OrganizationId equals org.Id
                                where domain.IsEnabled
                                from snapshot in dbContext.DomainRegistrationSnapshots.AsNoTracking()
                                    .Where(s => s.MonitoredDomainId == domain.Id)
                                    .OrderByDescending(s => s.CheckedAt).ThenByDescending(s => s.Id)
                                    .Take(1)
                                where snapshot.Succeeded && snapshot.ExpiresAt <= notice
                                orderby snapshot.ExpiresAt, domain.Id
                                select new { domain.Id, domain.RegistrableDomain, org.Name, ExpiresAt = snapshot.ExpiresAt!.Value, OrganizationId = org.Id })
            .Take(DashboardListSize)
            .ToListAsync(cancellationToken);
        var registrations = expiryRows.Select(r => new DashboardRegistration(
            r.Id, r.RegistrableDomain, r.Name, r.ExpiresAt, ExpirationEvaluator.DaysRemaining(r.ExpiresAt, now),
            ExpirationEvaluator.Evaluate(r.ExpiresAt, now), r.OrganizationId))
            .ToList();
        var pendingChecks = await visible.CountAsync(d => d.CheckRequestedAt != null, cancellationToken);

        var openAlerts = await alerts.CountOpenAsync(cancellationToken, organizationId);
        var latestAlerts = await alerts.ListLatestAsync(DashboardListSize, organizationId, cancellationToken);

        var activeIds = await visible.Where(d => d.IsEnabled).Select(d => d.Id).ToListAsync(cancellationToken);
        var latest = await LatestForDomainsAsync(activeIds, cancellationToken);
        var grades = activeIds
            .Select(id => latest.Grade(id, now)?.Letter)
            .OfType<char>()
            .CountBy(letter => letter)
            .ToDictionary();
        var gradeCounts = DomainGrader.Letters.ToDictionary(letter => letter, letter => grades.GetValueOrDefault(letter));

        return new Dashboard(
            organizationCount, domainCount, counts, needingAttention, latestChecks, dnsChanges, registrations, pendingChecks, openAlerts, latestAlerts,
            gradeCounts);
    }
}
