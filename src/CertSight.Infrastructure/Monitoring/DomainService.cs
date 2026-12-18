using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CertSight.Infrastructure.Monitoring;

public enum DomainOperationStatus
{
    Succeeded,
    NotFound,
    OrganizationNotFound,
    InvalidHostname,
    Duplicate,
}

public sealed record DomainAnalysisValues(
    TlsMode TlsMode, AnalysisOptions ExcludedAnalyses, IReadOnlyList<string>? DkimSelectors = null, bool IgnoreAddressChanges = false,
    string HttpPath = "/", string? ExpectedKeyword = null, bool HttpExcluded = false, int? FailureThreshold = null);

public sealed record DomainOperationResult(DomainOperationStatus Status, HostnameError? HostnameError = null);

public sealed record DomainListItem(
    Guid Id, Guid OrganizationId, string OrganizationName, string Hostname, int Port, string RegistrableDomain, bool IsEnabled);

public enum DomainExpiryFilter
{
    Any,
    Expired,
    WithinThirtyDays,
    Unknown,
}

public enum DomainListOrder
{
    Organization,
    Hostname,
    CertificateExpiry,
    RegistrationExpiry,
}

public sealed record DomainListFilter(
    Guid? OrganizationId, string? Search, bool? IsEnabled, DomainExpiryFilter Expiry, DomainListOrder Order);

/// <summary>
/// Monitored domains of the current tenant. Reads and changes go through the tenant query filters:
/// a domain or organization of another MSP account, or outside the memberships of a client user, is not found.
/// </summary>
public sealed partial class DomainService(
    CertSightDbContext dbContext, ITenantContext tenant, IPublicSuffixList publicSuffixList, TimeProvider timeProvider, ILogger<DomainService> logger)
{
    public Task<QueryPage<DomainListItem>> ListPageAsync(
        DomainListFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var organizationId = filter.OrganizationId;
        var isEnabled = filter.IsEnabled;
        var query =
            from d in dbContext.MonitoredDomains.AsNoTracking()
            join o in dbContext.Organizations.AsNoTracking() on d.OrganizationId equals o.Id
            where (organizationId == null || d.OrganizationId == organizationId) && (isEnabled == null || d.IsEnabled == isEnabled)
            let certificateExpiry = dbContext.SslCertificateSnapshots.Where(s => s.MonitoredDomainId == d.Id)
                .OrderByDescending(s => s.CheckedAt).ThenByDescending(s => s.Id)
                .Select(s => s.Succeeded ? s.NotAfter : null).FirstOrDefault()
            let registrationExpiry = dbContext.DomainRegistrationSnapshots.Where(s => s.MonitoredDomainId == d.Id)
                .OrderByDescending(s => s.CheckedAt).ThenByDescending(s => s.Id)
                .Select(s => s.Succeeded ? s.ExpiresAt : null).FirstOrDefault()
            select new { Domain = d, Organization = o, CertificateExpiry = certificateExpiry, RegistrationExpiry = registrationExpiry };

        var searchTerm = filter.Search?.Trim();
        if (!string.IsNullOrEmpty(searchTerm))
        {
            var escapedSearch = searchTerm.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);
            var pattern = $"%{escapedSearch}%";
            query = query.Where(domain =>
                EF.Functions.ILike(domain.Domain.Hostname, pattern, "\\")
                || EF.Functions.ILike(domain.Organization.Name, pattern, "\\"));
        }

        var now = timeProvider.GetUtcNow();
        var soon = now.AddDays(ExpirationEvaluator.NoticeDays);
        query = filter.Expiry switch
        {
            DomainExpiryFilter.Expired => query.Where(domain => domain.CertificateExpiry <= now),
            DomainExpiryFilter.WithinThirtyDays => query.Where(domain => domain.CertificateExpiry > now && domain.CertificateExpiry <= soon),
            DomainExpiryFilter.Unknown => query.Where(domain => domain.CertificateExpiry == null),
            _ => query,
        };

        var ordered = (filter.Order switch
        {
            DomainListOrder.Hostname => query.OrderBy(domain => domain.Domain.Hostname),
            DomainListOrder.CertificateExpiry => query.OrderBy(domain => domain.CertificateExpiry == null).ThenBy(domain => domain.CertificateExpiry),
            DomainListOrder.RegistrationExpiry => query.OrderBy(domain => domain.RegistrationExpiry == null).ThenBy(domain => domain.RegistrationExpiry),
            _ => query.OrderBy(domain => domain.Organization.Name),
        })
            .ThenBy(domain => domain.Domain.Hostname)
            .ThenBy(domain => domain.Domain.Port)
            .ThenBy(domain => domain.Domain.Id)
            .Select(domain => new DomainListItem(
                domain.Domain.Id, domain.Organization.Id, domain.Organization.Name, domain.Domain.Hostname,
                domain.Domain.Port, domain.Domain.RegistrableDomain, domain.Domain.IsEnabled));

        return QueryPage<DomainListItem>.LoadAsync(ordered, page, pageSize, cancellationToken);
    }

    public Task<DomainListItem?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.MonitoredDomains.AsNoTracking()
            .Where(d => d.Id == id)
            .Join(
                dbContext.Organizations,
                d => d.OrganizationId,
                o => o.Id,
                (d, o) => new DomainListItem(d.Id, o.Id, o.Name, d.Hostname, d.Port, d.RegistrableDomain, d.IsEnabled))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<DomainOperationResult> CreateAsync(Guid organizationId, string hostname, int port, CancellationToken cancellationToken)
    {
        var mspAccountId = tenant.MspAccountId
            ?? throw new InvalidOperationException("A domain can only be created for a tenant.");

        if (!await dbContext.Organizations.AnyAsync(o => o.Id == organizationId, cancellationToken))
        {
            return new(DomainOperationStatus.OrganizationNotFound);
        }

        var validation = HostnameValidator.Validate(hostname, publicSuffixList);
        if (!validation.IsValid)
        {
            return new(DomainOperationStatus.InvalidHostname, validation.Error);
        }

        if (await ExistsAsync(organizationId, validation.Hostname!, port, null, cancellationToken))
        {
            return new(DomainOperationStatus.Duplicate);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await MspAccountLock.AcquireAsync(dbContext, mspAccountId, cancellationToken);
        var settings = await GetSettingsAsync(mspAccountId, cancellationToken);
        var domain = AddDomain(settings, organizationId, validation.Hostname!, port, validation.RegistrableDomain!, timeProvider.GetUtcNow());

        var result = await SaveAsync(domain, "created", cancellationToken);
        if (result.Status == DomainOperationStatus.Succeeded)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public async Task<DomainOperationResult> UpdateAsync(Guid id, string hostname, int port, bool isEnabled, CancellationToken cancellationToken)
    {
        var domain = await dbContext.MonitoredDomains.SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (domain is null)
        {
            return new(DomainOperationStatus.NotFound);
        }

        var validation = HostnameValidator.Validate(hostname, publicSuffixList);
        if (!validation.IsValid)
        {
            return new(DomainOperationStatus.InvalidHostname, validation.Error);
        }

        if (await ExistsAsync(domain.OrganizationId, validation.Hostname!, port, id, cancellationToken))
        {
            return new(DomainOperationStatus.Duplicate);
        }

        domain.ChangeAddress(validation.Hostname!, port, validation.RegistrableDomain!);
        if (isEnabled)
        {
            domain.Enable();
        }
        else
        {
            domain.Disable();
        }

        return await SaveAsync(domain, isEnabled ? "updated (enabled)" : "updated (disabled)", cancellationToken);
    }

    /// <returns><see langword="null"/> if the domain is not visible to the current tenant.</returns>
    public Task<DomainAnalysisValues?> GetAnalysesAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.MonitoredDomains.AsNoTracking()
            .Where(d => d.Id == id)
            .Select(d => new DomainAnalysisValues(
                d.TlsMode, d.ExcludedAnalyses, d.DkimSelectors, d.IgnoreAddressChanges, d.HttpPath, d.ExpectedKeyword, d.HttpExcluded,
                d.FailureThreshold))
            .SingleOrDefaultAsync(cancellationToken);

    /// <returns><see langword="false"/> if the domain is not visible to the current tenant.</returns>
    public async Task<bool> UpdateAnalysesAsync(Guid id, DomainAnalysisValues values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var domain = await dbContext.MonitoredDomains.SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (domain is null)
        {
            return false;
        }

        domain.ChangeAnalyses(values.TlsMode, values.ExcludedAnalyses, values.DkimSelectors, values.IgnoreAddressChanges);
        domain.ChangeHttp(values.HttpPath, values.ExpectedKeyword, values.HttpExcluded);
        domain.ChangeFailureThreshold(values.FailureThreshold);
        await dbContext.SaveChangesAsync(cancellationToken);
        LogAnalysesChanged(logger, domain.Id, values.TlsMode, values.ExcludedAnalyses, tenant.UserId, domain.MspAccountId);
        return true;
    }

    /// <returns><see langword="false"/> if the domain is not visible to the current tenant.</returns>
    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var domain = await dbContext.MonitoredDomains.SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (domain is null)
        {
            return false;
        }

        dbContext.MonitoredDomains.Remove(domain);
        await dbContext.SaveChangesAsync(cancellationToken);
        LogChanged(logger, domain.Id, "deleted", tenant.UserId, domain.MspAccountId);
        return true;
    }

    private Task<bool> ExistsAsync(Guid organizationId, string hostname, int port, Guid? exceptId, CancellationToken cancellationToken) =>
        dbContext.MonitoredDomains.AnyAsync(
            d => d.OrganizationId == organizationId && d.Hostname == hostname && d.Port == port && d.Id != exceptId,
            cancellationToken);

    private async Task<MonitoringSettings> GetSettingsAsync(Guid accountId, CancellationToken cancellationToken) =>
        await dbContext.MonitoringSettings.SingleOrDefaultAsync(cancellationToken) ?? new MonitoringSettings(accountId);

    private MonitoredDomain AddDomain(
        MonitoringSettings settings, Guid organizationId, string hostname, int port, string registrableDomain, DateTimeOffset now)
    {
        var domain = new MonitoredDomain(settings.MspAccountId, organizationId, hostname, port, registrableDomain);
        dbContext.MonitoredDomains.Add(domain);
        foreach (var kind in new[] { CheckKinds.Ssl, CheckKinds.Dns, CheckKinds.Registration, CheckKinds.Http })
        {
            var monitor = new DomainMonitor(settings.MspAccountId, domain.Id, kind, settings.CheckIntervalMinutes, now);
            monitor.ApplySettings(settings);
            dbContext.DomainMonitors.Add(monitor);
        }

        return domain;
    }

    private async Task<DomainOperationResult> SaveAsync(MonitoredDomain domain, string change, CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            LogChanged(logger, domain.Id, change, tenant.UserId, domain.MspAccountId);
            return new(DomainOperationStatus.Succeeded);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Same domain added concurrently (unique index on organization, hostname and port).
            dbContext.ChangeTracker.Clear();
            return new(DomainOperationStatus.Duplicate);
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Domain {DomainId} analyses changed (TLS {TlsMode}, excluded {ExcludedAnalyses}) by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogAnalysesChanged(
        ILogger logger, Guid domainId, TlsMode tlsMode, AnalysisOptions excludedAnalyses, Guid? actorId, Guid mspAccountId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Domain {DomainId} {Change} by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogChanged(ILogger logger, Guid domainId, string change, Guid? actorId, Guid mspAccountId);
}
