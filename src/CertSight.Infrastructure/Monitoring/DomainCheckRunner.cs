using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Checks a domain (SSL/TLS then DNS) and records both snapshots. Runs in the tenant of the current scope:
/// the Web user for a manual check, the MSP account of the domain for the Worker.
/// </summary>
public sealed class DomainCheckRunner(
    CertSightDbContext dbContext, ISslCertificateChecker sslChecker, IDnsChecker dnsChecker, TimeProvider timeProvider)
{
    /// <returns><see langword="false"/> if the domain is not visible to the current tenant.</returns>
    public async Task<bool> RunAsync(Guid domainId, CancellationToken cancellationToken)
    {
        var domain = await dbContext.MonitoredDomains.SingleOrDefaultAsync(d => d.Id == domainId, cancellationToken);
        if (domain is null)
        {
            return false;
        }

        var ssl = await sslChecker.CheckAsync(domain.Hostname, domain.Port, cancellationToken);
        var dns = await dnsChecker.CheckAsync(domain.Hostname, cancellationToken);
        var now = timeProvider.GetUtcNow();

        var previousSsl = await dbContext.SslCertificateSnapshots
            .Where(s => s.MonitoredDomainId == domainId && s.Succeeded)
            .OrderByDescending(s => s.CheckedAt)
            .Select(s => s.Thumbprint)
            .FirstOrDefaultAsync(cancellationToken);
        dbContext.SslCertificateSnapshots.Add(new SslCertificateSnapshot(
            domain, now, ssl, ssl.Succeeded && previousSsl is not null && previousSsl != ssl.Thumbprint));

        var previousDns = await dbContext.DnsRecordSnapshots
            .Where(s => s.MonitoredDomainId == domainId && s.Succeeded)
            .OrderByDescending(s => s.CheckedAt)
            .Select(s => new { s.Records, s.Fingerprint })
            .FirstOrDefaultAsync(cancellationToken);
        dbContext.DnsRecordSnapshots.Add(new DnsRecordSnapshot(domain, now, dns, previousDns?.Records, previousDns?.Fingerprint));

        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }
}
