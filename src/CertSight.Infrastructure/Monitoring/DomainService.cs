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

public sealed record DomainOperationResult(DomainOperationStatus Status, HostnameError? HostnameError = null);

public sealed record DomainListItem(
    Guid Id, Guid OrganizationId, string OrganizationName, string Hostname, int Port, string RegistrableDomain, bool IsEnabled);

public sealed record DomainPageResult(
    IReadOnlyList<DomainListItem> Items, int Page, int PageSize, int TotalCount, int TotalPages);

/// <summary>
/// Monitored domains of the current tenant. Reads and changes go through the tenant query filters:
/// a domain or organization of another MSP account, or outside the memberships of a client user, is not found.
/// </summary>
public sealed partial class DomainService(
    CertSightDbContext dbContext, ITenantContext tenant, IPublicSuffixList publicSuffixList, TimeProvider timeProvider, ILogger<DomainService> logger)
{
    public Task<List<DomainListItem>> ListAsync(CancellationToken cancellationToken, Guid? organizationId = null) =>
        (from d in dbContext.MonitoredDomains
         join o in dbContext.Organizations on d.OrganizationId equals o.Id
         where organizationId == null || d.OrganizationId == organizationId
         orderby o.Name, d.Hostname, d.Port, d.Id
         select new DomainListItem(d.Id, o.Id, o.Name, d.Hostname, d.Port, d.RegistrableDomain, d.IsEnabled))
            .ToListAsync(cancellationToken);

    public async Task<DomainPageResult> ListPageAsync(
        int page, int pageSize, Guid? organizationId, string? search, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        page = Math.Max(page, 1);

        var query =
            from d in dbContext.MonitoredDomains.AsNoTracking()
            join o in dbContext.Organizations.AsNoTracking() on d.OrganizationId equals o.Id
            where organizationId == null || d.OrganizationId == organizationId
            select new { Domain = d, Organization = o };

        var searchTerm = search?.Trim();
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

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);
        var currentPage = totalPages == 0 ? 1 : Math.Min(page, totalPages);
        var items = await query
            .OrderBy(domain => domain.Organization.Name)
            .ThenBy(domain => domain.Domain.Hostname)
            .ThenBy(domain => domain.Domain.Port)
            .ThenBy(domain => domain.Domain.Id)
            .Skip((currentPage - 1) * pageSize)
            .Take(pageSize)
            .Select(domain => new DomainListItem(
                domain.Domain.Id, domain.Organization.Id, domain.Organization.Name, domain.Domain.Hostname,
                domain.Domain.Port, domain.Domain.RegistrableDomain, domain.Domain.IsEnabled))
            .ToListAsync(cancellationToken);

        return new DomainPageResult(items, currentPage, pageSize, totalCount, totalPages);
    }

    public Task<DomainListItem?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.MonitoredDomains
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
        var domain = new MonitoredDomain(mspAccountId, organizationId, validation.Hostname!, port, validation.RegistrableDomain!);
        dbContext.MonitoredDomains.Add(domain);
        var settings = await dbContext.MonitoringSettings.SingleOrDefaultAsync(cancellationToken) ?? new MonitoringSettings(mspAccountId);
        var now = timeProvider.GetUtcNow();
        foreach (var kind in new[] { CheckKinds.Ssl, CheckKinds.Dns, CheckKinds.Registration })
        {
            var monitor = new DomainMonitor(mspAccountId, domain.Id, kind, settings.CheckIntervalMinutes, now);
            monitor.ApplySettings(settings);
            dbContext.DomainMonitors.Add(monitor);
        }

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

    [LoggerMessage(Level = LogLevel.Information, Message = "Domain {DomainId} {Change} by {ActorId} in MSP account {MspAccountId}.")]
    private static partial void LogChanged(ILogger logger, Guid domainId, string change, Guid? actorId, Guid mspAccountId);
}
