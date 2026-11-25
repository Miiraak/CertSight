using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

public sealed record BulkCheckResult(int Checked, int Queued);

/// <summary>
/// "Check everything now": checks the active domains of the current tenant right away, without waiting for the Worker.
/// Beyond <see cref="MaxImmediateChecks"/> domains the rest is queued for the Worker, so a request stays short.
/// </summary>
public sealed class ManualCheckService(
    CertSightDbContext dbContext,
    ITenantContext tenant,
    MonitoringSettingsService settings,
    IServiceScopeFactory scopeFactory,
    IOptions<MonitoringOptions> options,
    TimeProvider timeProvider)
{
    public const int MaxImmediateChecks = 20;

    public async Task<BulkCheckResult> CheckAllAsync(CancellationToken cancellationToken, Guid? organizationId = null)
    {
        var accountId = tenant.MspAccountId ?? throw new InvalidOperationException("Checks can only be requested for a tenant.");
        var kinds = (await settings.GetAsync(cancellationToken)).EnabledKinds;
        if (kinds == CheckKinds.None)
        {
            return new(0, 0);
        }

        var domains = await dbContext.MonitoredDomains
            .Where(d => d.IsEnabled && (organizationId == null || d.OrganizationId == organizationId))
            .OrderBy(d => d.Hostname).ToListAsync(cancellationToken);
        var queued = domains.Skip(MaxImmediateChecks).ToList();
        if (queued.Count > 0)
        {
            var now = timeProvider.GetUtcNow();
            queued.ForEach(d => d.RequestCheck(now));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var immediate = domains.Take(MaxImmediateChecks).Select(d => d.Id).ToList();
        await Parallel.ForEachAsync(
            immediate,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.Value.MaxParallelChecks), CancellationToken = cancellationToken },
            async (domainId, token) =>
            {
                // One scope (and DbContext) per domain: a DbContext is not thread-safe.
                await using var scope = scopeFactory.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(accountId);
                await scope.ServiceProvider.GetRequiredService<DomainCheckRunner>().RunAsync(domainId, kinds, token);
            });

        return new(immediate.Count, queued.Count);
    }
}
