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
    AlertService alertService,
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

        // The network calls of the selected kinds run concurrently; results are then stored one after the other.
        var ssl = kinds.HasFlag(CheckKinds.Ssl)
            ? GuardAsync(() => sslChecker.CheckAsync(domain.Hostname, domain.Port, cancellationToken), SslCheckResult.Failure, cancellationToken)
            : null;
        var dns = kinds.HasFlag(CheckKinds.Dns)
            ? GuardAsync(() => dnsChecker.CheckAsync(domain.Hostname, cancellationToken), DnsCheckResult.Failure, cancellationToken)
            : null;
        var registration = kinds.HasFlag(CheckKinds.Registration)
            ? GuardAsync(
                () => registrationChecker.CheckAsync(domain.RegistrableDomain, cancellationToken), DomainRegistrationResult.Failure, cancellationToken)
            : null;

        if (ssl is not null)
        {
            await StoreSslAsync(domain, await ssl, cancellationToken);
        }

        if (dns is not null)
        {
            await StoreDnsAsync(domain, await dns, cancellationToken);
        }

        if (registration is not null)
        {
            dbContext.DomainRegistrationSnapshots.Add(new DomainRegistrationSnapshot(domain, timeProvider.GetUtcNow(), await registration));
        }

        domain.ClearCheckRequest();
        await dbContext.SaveChangesAsync(cancellationToken);
        await alertService.EvaluateAsync(domain, cancellationToken);
        return true;
    }

    private async Task StoreSslAsync(MonitoredDomain domain, SslCheckResult result, CancellationToken cancellationToken)
    {
        var previous = await dbContext.SslCertificateSnapshots
            .Where(s => s.MonitoredDomainId == domain.Id && s.Succeeded)
            .OrderByDescending(s => s.CheckedAt)
            .Select(s => s.Thumbprint)
            .FirstOrDefaultAsync(cancellationToken);
        dbContext.SslCertificateSnapshots.Add(new SslCertificateSnapshot(
            domain, timeProvider.GetUtcNow(), result, result.Succeeded && previous is not null && previous != result.Thumbprint));
    }

    private async Task StoreDnsAsync(MonitoredDomain domain, DnsCheckResult result, CancellationToken cancellationToken)
    {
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
