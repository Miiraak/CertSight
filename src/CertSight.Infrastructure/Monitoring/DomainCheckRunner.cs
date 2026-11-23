using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Checks a domain (SSL/TLS, DNS, registration) and records one snapshot per kind. Runs in the tenant of the current scope:
/// the Web user for a manual check, the MSP account of the domain for the Worker.
/// A failing kind is recorded as a failed snapshot and does not stop the others.
/// </summary>
public sealed class DomainCheckRunner(
    CertSightDbContext dbContext,
    ISslCertificateChecker sslChecker,
    IDnsChecker dnsChecker,
    IDomainRegistrationChecker registrationChecker,
    TimeProvider timeProvider)
{
    /// <returns><see langword="false"/> if the domain is not visible to the current tenant.</returns>
    public async Task<bool> RunAsync(Guid domainId, CheckKinds kinds, CancellationToken cancellationToken)
    {
        var domain = await dbContext.MonitoredDomains.SingleOrDefaultAsync(d => d.Id == domainId, cancellationToken);
        if (domain is null)
        {
            return false;
        }

        if (kinds.HasFlag(CheckKinds.Ssl))
        {
            await CheckSslAsync(domain, cancellationToken);
        }

        if (kinds.HasFlag(CheckKinds.Dns))
        {
            await CheckDnsAsync(domain, cancellationToken);
        }

        if (kinds.HasFlag(CheckKinds.Registration))
        {
            var result = await GuardAsync(
                () => registrationChecker.CheckAsync(domain.RegistrableDomain, cancellationToken), DomainRegistrationResult.Failure, cancellationToken);
            dbContext.DomainRegistrationSnapshots.Add(new DomainRegistrationSnapshot(domain, timeProvider.GetUtcNow(), result));
        }

        domain.ClearCheckRequest();
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task CheckSslAsync(MonitoredDomain domain, CancellationToken cancellationToken)
    {
        var result = await GuardAsync(
            () => sslChecker.CheckAsync(domain.Hostname, domain.Port, cancellationToken), SslCheckResult.Failure, cancellationToken);
        var previous = await dbContext.SslCertificateSnapshots
            .Where(s => s.MonitoredDomainId == domain.Id && s.Succeeded)
            .OrderByDescending(s => s.CheckedAt)
            .Select(s => s.Thumbprint)
            .FirstOrDefaultAsync(cancellationToken);
        dbContext.SslCertificateSnapshots.Add(new SslCertificateSnapshot(
            domain, timeProvider.GetUtcNow(), result, result.Succeeded && previous is not null && previous != result.Thumbprint));
    }

    private async Task CheckDnsAsync(MonitoredDomain domain, CancellationToken cancellationToken)
    {
        var result = await GuardAsync(() => dnsChecker.CheckAsync(domain.Hostname, cancellationToken), DnsCheckResult.Failure, cancellationToken);
        var previous = await dbContext.DnsRecordSnapshots
            .Where(s => s.MonitoredDomainId == domain.Id && s.Succeeded)
            .OrderByDescending(s => s.CheckedAt)
            .Select(s => new { s.Records, s.Fingerprint })
            .FirstOrDefaultAsync(cancellationToken);
        dbContext.DnsRecordSnapshots.Add(new DnsRecordSnapshot(domain, timeProvider.GetUtcNow(), result, previous?.Records, previous?.Fingerprint));
    }

    private static async Task<T> GuardAsync<T>(Func<Task<T>> check, Func<string, T> failure, CancellationToken cancellationToken)
    {
        try
        {
            return await check();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return failure(ex.Message);
        }
    }
}
