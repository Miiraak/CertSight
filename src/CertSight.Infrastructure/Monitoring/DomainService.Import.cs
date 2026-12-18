using System.Globalization;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CertSight.Infrastructure.Monitoring;

public enum DomainImportError
{
    Empty,
    LimitExceeded,
    ConcurrentChange,
}

public enum DomainImportLineError
{
    Format,
    Hostname,
    Port,
    OrganizationNotFound,
    AmbiguousOrganization,
    Duplicate,
}

public sealed record DomainImportLine(
    int Number, string Address, string Organization, int Port = MonitoredDomain.DefaultPort, Guid OrganizationId = default,
    string? RegistrableDomain = null, DomainImportLineError? Error = null, HostnameError? HostnameError = null);

public sealed record DomainImportResult(
    IReadOnlyList<DomainImportLine> Lines, DomainImportError? Error = null, int Imported = 0)
{
    public bool CanImport => Error is null && Lines.Count > 0 && Lines.All(line => line.Error is null);
}

public sealed partial class DomainService
{
    public const int MaxImportRows = 100;
    public const int MaxImportLength = 32_000;

    public Task<DomainImportResult> PreviewImportAsync(string? text, CancellationToken cancellationToken) =>
        ValidateImportAsync(text, cancellationToken);

    public async Task<DomainImportResult> ImportAsync(string? text, CancellationToken cancellationToken)
    {
        var accountId = tenant.MspAccountId ?? throw new InvalidOperationException("Domains can only be imported for a tenant.");
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await MspAccountLock.AcquireAsync(dbContext, accountId, cancellationToken);
        var result = await ValidateImportAsync(text, cancellationToken);
        if (!result.CanImport)
        {
            return result;
        }

        var settings = await GetSettingsAsync(accountId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var domains = result.Lines.Select(line =>
            AddDomain(settings, line.OrganizationId, line.Address, line.Port, line.RegistrableDomain!, now)).ToArray();
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation })
        {
            dbContext.ChangeTracker.Clear();
            return result with { Error = DomainImportError.ConcurrentChange };
        }

        foreach (var domain in domains)
        {
            LogChanged(logger, domain.Id, "imported", tenant.UserId, accountId);
        }

        return result with { Imported = domains.Length };
    }

    private async Task<DomainImportResult> ValidateImportAsync(string? text, CancellationToken cancellationToken)
    {
        if (text is { Length: > MaxImportLength })
        {
            return new([], DomainImportError.LimitExceeded);
        }

        using var reader = new StringReader(text ?? string.Empty);
        var lines = new List<DomainImportLine>();
        for (var number = 1; reader.ReadLine() is { } input; number++)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                continue;
            }

            if (lines.Count == MaxImportRows)
            {
                return new([], DomainImportError.LimitExceeded);
            }

            lines.Add(ParseImportLine(input, number));
        }

        if (lines.Count == 0)
        {
            return new([], DomainImportError.Empty);
        }

        var valid = lines.Where(line => line.Error is null).ToArray();
        var names = valid.Select(line => line.Organization).Distinct(StringComparer.Ordinal).ToArray();
        var organizations = (await dbContext.Organizations.AsNoTracking()
                .Where(organization => names.Contains(organization.Name))
                .Select(organization => new { organization.Id, organization.Name })
                .ToListAsync(cancellationToken))
            .ToLookup(organization => organization.Name, organization => organization.Id, StringComparer.Ordinal);
        var organizationIds = organizations.SelectMany(group => group).ToArray();
        var addresses = valid.Select(line => line.Address).Distinct(StringComparer.Ordinal).ToArray();
        var existing = await dbContext.MonitoredDomains.AsNoTracking()
            .Where(domain => organizationIds.Contains(domain.OrganizationId) && addresses.Contains(domain.Hostname))
            .Select(domain => new { domain.OrganizationId, domain.Hostname, domain.Port }).ToListAsync(cancellationToken);
        var seen = existing.Select(domain => (domain.OrganizationId, domain.Hostname, domain.Port)).ToHashSet();

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Error is not null)
            {
                continue;
            }

            var matches = organizations[line.Organization].Take(2).ToArray();
            lines[i] = matches.Length switch
            {
                0 => line with { Error = DomainImportLineError.OrganizationNotFound },
                > 1 => line with { Error = DomainImportLineError.AmbiguousOrganization },
                _ when !seen.Add((matches[0], line.Address, line.Port)) => line with { Error = DomainImportLineError.Duplicate },
                _ => line with { OrganizationId = matches[0] },
            };
        }

        return new(lines);
    }

    private DomainImportLine ParseImportLine(string input, int number)
    {
        var fields = input.Split(';', 2, StringSplitOptions.TrimEntries);
        if (fields.Length != 2 || fields.Any(string.IsNullOrWhiteSpace))
        {
            return new(number, input.Trim(), string.Empty, Error: DomainImportLineError.Format);
        }

        var line = new DomainImportLine(number, fields[0], fields[1]);
        var parts = line.Address.Split(':', 2, StringSplitOptions.TrimEntries);
        var validation = HostnameValidator.Validate(parts[0], publicSuffixList);
        if (!validation.IsValid)
        {
            return line with { Error = DomainImportLineError.Hostname, HostnameError = validation.Error };
        }

        var port = MonitoredDomain.DefaultPort;
        if (parts.Length == 2
            && (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535))
        {
            return line with { Error = DomainImportLineError.Port };
        }

        return line with { Address = validation.Hostname!, Port = port, RegistrableDomain = validation.RegistrableDomain };
    }
}
