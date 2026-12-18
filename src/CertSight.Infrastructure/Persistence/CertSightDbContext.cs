using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Persistence;

public sealed class CertSightDbContext(DbContextOptions<CertSightDbContext> options, ITenantContext tenant)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<MspAccount> MspAccounts => Set<MspAccount>();

    public DbSet<Organization> Organizations => Set<Organization>();

    public DbSet<OrganizationMembership> OrganizationMemberships => Set<OrganizationMembership>();

    public DbSet<MonitoredDomain> MonitoredDomains => Set<MonitoredDomain>();

    public DbSet<DomainMonitor> DomainMonitors => Set<DomainMonitor>();

    public DbSet<SslCertificateSnapshot> SslCertificateSnapshots => Set<SslCertificateSnapshot>();

    public DbSet<DnsRecordSnapshot> DnsRecordSnapshots => Set<DnsRecordSnapshot>();

    public DbSet<DomainRegistrationSnapshot> DomainRegistrationSnapshots => Set<DomainRegistrationSnapshot>();

    public DbSet<HttpCheckSnapshot> HttpCheckSnapshots => Set<HttpCheckSnapshot>();

    public DbSet<Alert> Alerts => Set<Alert>();

    public DbSet<MonitoringSettings> MonitoringSettings => Set<MonitoringSettings>();

    public DbSet<SmtpSettings> SmtpSettings => Set<SmtpSettings>();

    public DbSet<NotificationMessage> NotificationMessages => Set<NotificationMessage>();

    public DbSet<WorkerHeartbeat> WorkerHeartbeats => Set<WorkerHeartbeat>();

    public DbSet<WorkerControl> WorkerControls => Set<WorkerControl>();

    public DbSet<ServerSettings> ServerSettings => Set<ServerSettings>();

    // Read at query execution: the model is shared, the tenant is per context instance.
    private Guid? TenantMspAccountId => tenant.MspAccountId;

    private Guid? TenantUserId => tenant.UserId;

    private bool TenantIsRestrictedToMemberships => tenant.IsRestrictedToMemberships;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(CertSightDbContext).Assembly);
        ApplyTenantQueryFilters(builder);
    }

    /// <summary>
    /// Tenant isolation (docs/architecture.md §5). Without a tenant, MspAccountId is null and every filter is false.
    /// <see cref="AppUser"/> is not filtered: Identity looks users up across MSP accounts to sign in
    /// and to enforce unique e-mail addresses, before any tenant exists.
    /// </summary>
    private void ApplyTenantQueryFilters(ModelBuilder builder)
    {
        builder.Entity<Organization>().HasQueryFilter(o =>
            o.MspAccountId == TenantMspAccountId
            && (!TenantIsRestrictedToMemberships
                || OrganizationMemberships.Any(m => m.OrganizationId == o.Id && m.AppUserId == TenantUserId)));

        builder.Entity<OrganizationMembership>().HasQueryFilter(m =>
            m.MspAccountId == TenantMspAccountId
            && (!TenantIsRestrictedToMemberships || m.AppUserId == TenantUserId));

        builder.Entity<MonitoredDomain>().HasQueryFilter(d =>
            d.MspAccountId == TenantMspAccountId
            && (!TenantIsRestrictedToMemberships
                || OrganizationMemberships.Any(m => m.OrganizationId == d.OrganizationId && m.AppUserId == TenantUserId)));

        builder.Entity<DomainMonitor>().HasQueryFilter(m =>
            m.MspAccountId == TenantMspAccountId
            && (!TenantIsRestrictedToMemberships
                || MonitoredDomains.Any(d => d.Id == m.MonitoredDomainId)));

        builder.Entity<SslCertificateSnapshot>().HasQueryFilter(s =>
            s.MspAccountId == TenantMspAccountId
            && (!TenantIsRestrictedToMemberships
                || MonitoredDomains.Any(d => d.Id == s.MonitoredDomainId)));

        builder.Entity<DnsRecordSnapshot>().HasQueryFilter(s =>
            s.MspAccountId == TenantMspAccountId
            && (!TenantIsRestrictedToMemberships
                || MonitoredDomains.Any(d => d.Id == s.MonitoredDomainId)));

        builder.Entity<DomainRegistrationSnapshot>().HasQueryFilter(s =>
            s.MspAccountId == TenantMspAccountId
            && (!TenantIsRestrictedToMemberships
                || MonitoredDomains.Any(d => d.Id == s.MonitoredDomainId)));

        builder.Entity<HttpCheckSnapshot>().HasQueryFilter(s =>
            s.MspAccountId == TenantMspAccountId
            && (!TenantIsRestrictedToMemberships
                || MonitoredDomains.Any(d => d.Id == s.MonitoredDomainId)));

        builder.Entity<Alert>().HasQueryFilter(a =>
            a.MspAccountId == TenantMspAccountId
            && (!TenantIsRestrictedToMemberships
                || MonitoredDomains.Any(d => d.Id == a.MonitoredDomainId)));

        // Settings concern the whole MSP account: only its administrators and operators read them.
        builder.Entity<MonitoringSettings>().HasQueryFilter(s =>
            s.MspAccountId == TenantMspAccountId && !TenantIsRestrictedToMemberships);
        builder.Entity<SmtpSettings>().HasQueryFilter(s =>
            s.MspAccountId == TenantMspAccountId && !TenantIsRestrictedToMemberships);
        builder.Entity<NotificationMessage>().HasQueryFilter(m =>
            m.MspAccountId == TenantMspAccountId && !TenantIsRestrictedToMemberships);
    }
}
