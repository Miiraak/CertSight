using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Checks a domain (SSL/TLS, DNS, registration) and records one snapshot per kind. Runs in the tenant of the current scope:
/// the Web user for a manual check, the MSP account of the domain for the Worker.
/// A failing kind is recorded as a failed snapshot and does not stop the others.
/// </summary>
public sealed partial class DomainCheckRunner(
    CertSightDbContext dbContext,
    ISslCertificateChecker sslChecker,
    IDnsChecker dnsChecker,
    IDomainRegistrationChecker registrationChecker,
    IHttpChecker httpChecker,
    AlertService alertService,
    DomainCheckLimiter limiter,
    TimeProvider timeProvider,
    ILogger<DomainCheckRunner> logger)
{
    internal static readonly TimeSpan SharedRegistrationLifetime = TimeSpan.FromHours(1);

    /// <returns><see langword="false"/> if the domain is not visible to the current tenant.</returns>
    public Task<bool> RunAsync(Guid domainId, CheckKinds kinds, CancellationToken cancellationToken, bool updateSchedule = true) =>
        limiter.RunAsync(() => RunCoreAsync(domainId, kinds, updateSchedule, cancellationToken), cancellationToken);

    private async Task<bool> RunCoreAsync(Guid domainId, CheckKinds kinds, bool updateSchedule, CancellationToken cancellationToken)
    {
        var domain = await dbContext.MonitoredDomains.SingleOrDefaultAsync(d => d.Id == domainId, cancellationToken);
        if (domain is null)
        {
            return false;
        }

        var analyses = await dbContext.MonitoringSettings.AsNoTracking().Select(s => s.Analyses).SingleOrDefaultAsync(cancellationToken);
        var sslOptions = domain.SslOptions(analyses);

        // The network calls of the selected kinds run concurrently; results are then stored one after the other.
        var ssl = kinds.HasFlag(CheckKinds.Ssl)
            ? GuardAsync(
                () => sslChecker.CheckAsync(domain.Hostname, domain.Port, sslOptions, cancellationToken), SslCheckResult.Failure, cancellationToken)
            : null;
        var dns = kinds.HasFlag(CheckKinds.Dns)
            ? GuardAsync(
                () => dnsChecker.CheckAsync(domain.Hostname, domain.RegistrableDomain, domain.DnsOptions(analyses), cancellationToken),
                DnsCheckResult.Failure, cancellationToken)
            : null;
        // Queried before the network calls start: the context does not support concurrent operations.
        var sharedRegistration = kinds.HasFlag(CheckKinds.Registration) ? await SharedRegistrationAsync(domain, cancellationToken) : null;
        var registration = kinds.HasFlag(CheckKinds.Registration)
            ? sharedRegistration is not null
                ? Task.FromResult(sharedRegistration)
                : GuardAsync(
                    () => registrationChecker.CheckAsync(domain.RegistrableDomain, domain.RegistrationOptions(analyses), cancellationToken),
                    DomainRegistrationResult.Failure, cancellationToken)
            : null;

        // A mail server (STARTTLS) has no website; a domain can also exclude the check.
        var http = kinds.HasFlag(CheckKinds.Http) && domain is { HttpExcluded: false, TlsMode: TlsMode.Direct }
            ? GuardAsync(
                () => httpChecker.CheckAsync(domain.Hostname, domain.Port, new HttpCheckOptions(domain.HttpPath, domain.ExpectedKeyword), cancellationToken),
                HttpCheckResult.Failure, cancellationToken)
            : null;

        var failed = CheckKinds.None;
        if (ssl is not null)
        {
            var result = await ssl;
            failed |= result.Succeeded ? 0 : CheckKinds.Ssl;
            await StoreSslAsync(domain, result, cancellationToken);
        }

        if (dns is not null)
        {
            var result = await dns;
            failed |= result.Succeeded ? 0 : CheckKinds.Dns;
            await StoreDnsAsync(domain, result, cancellationToken);
        }

        if (registration is not null)
        {
            var result = await registration;
            failed |= result.Succeeded ? 0 : CheckKinds.Registration;
            await StoreRegistrationAsync(domain, result, cancellationToken);
        }

        if (http is not null)
        {
            var result = await http;
            failed |= result.Succeeded ? 0 : CheckKinds.Http;
            var previous = await dbContext.HttpCheckSnapshots.AsNoTracking()
                .Where(s => s.MonitoredDomainId == domain.Id && s.Succeeded)
                .OrderByDescending(s => s.CheckedAt)
                .FirstOrDefaultAsync(cancellationToken);
            dbContext.HttpCheckSnapshots.Add(new HttpCheckSnapshot(domain, timeProvider.GetUtcNow(), result, previous));
        }

        domain.ClearCheckRequest();
        if (updateSchedule)
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            var now = timeProvider.GetUtcNow();
            var selectedKinds = new[] { CheckKinds.Ssl, CheckKinds.Dns, CheckKinds.Registration, CheckKinds.Http }
                .Where(kind => kinds.HasFlag(kind)).ToArray();
            await dbContext.DomainMonitors
                .Where(m => m.MonitoredDomainId == domain.Id && selectedKinds.Contains(m.Kind)
                    && (m.LeaseExpiresAt == null || m.LeaseExpiresAt <= now))
                .ExecuteUpdateAsync(update => update.SetProperty(m => m.NextRunAt, m => now.AddMinutes(m.IntervalMinutes)), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        LogChecked(logger, domain.Id, kinds, failed, domain.MspAccountId);
        await alertService.EvaluateAsync(domain, cancellationToken);
        return true;
    }

    private async Task StoreSslAsync(MonitoredDomain domain, SslCheckResult result, CancellationToken cancellationToken)
    {
        var previous = await dbContext.SslCertificateSnapshots
            .Where(s => s.MonitoredDomainId == domain.Id && s.Succeeded)
            .OrderByDescending(s => s.CheckedAt)
            .Select(s => new { s.Thumbprint, s.Issuer })
            .FirstOrDefaultAsync(cancellationToken);
        var changed = result.Succeeded && previous is not null && previous.Thumbprint != result.Thumbprint;
        dbContext.SslCertificateSnapshots.Add(new SslCertificateSnapshot(
            domain, timeProvider.GetUtcNow(), result, changed, changed && SslAnalysis.IsAnotherAuthority(previous!.Issuer, result.Issuer)));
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

    /// <summary>
    /// Registration data checked less than <see cref="SharedRegistrationLifetime"/> ago for another domain of the MSP account with
    /// the same registrable domain: registries limit the request rate, and the answer is the same. The lookup stays within the tenant.
    /// </summary>
    private async Task<DomainRegistrationResult?> SharedRegistrationAsync(MonitoredDomain domain, CancellationToken cancellationToken)
    {
        var since = timeProvider.GetUtcNow() - SharedRegistrationLifetime;
        var siblings = dbContext.MonitoredDomains
            .Where(d => d.RegistrableDomain == domain.RegistrableDomain && d.Id != domain.Id)
            .Select(d => d.Id);
        var shared = await dbContext.DomainRegistrationSnapshots.AsNoTracking()
            .Where(s => s.Succeeded && s.CheckedAt >= since && siblings.Contains(s.MonitoredDomainId))
            .OrderByDescending(s => s.CheckedAt)
            .FirstOrDefaultAsync(cancellationToken);
        return shared?.ToResult();
    }

    private async Task StoreRegistrationAsync(MonitoredDomain domain, DomainRegistrationResult result, CancellationToken cancellationToken)
    {
        // Compared with the latest result of the same protocol: a WHOIS fallback in between must not hide a change.
        var previous = await dbContext.DomainRegistrationSnapshots.AsNoTracking()
            .Where(s => s.MonitoredDomainId == domain.Id && s.Succeeded && s.Source == result.Source)
            .OrderByDescending(s => s.CheckedAt)
            .FirstOrDefaultAsync(cancellationToken);
        dbContext.DomainRegistrationSnapshots.Add(new DomainRegistrationSnapshot(domain, timeProvider.GetUtcNow(), result, previous));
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

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Domain {DomainId} checked ({Kinds}); failed: {Failed}; MSP account {MspAccountId}.")]
    private static partial void LogChecked(ILogger logger, Guid domainId, CheckKinds kinds, CheckKinds failed, Guid mspAccountId);
}
