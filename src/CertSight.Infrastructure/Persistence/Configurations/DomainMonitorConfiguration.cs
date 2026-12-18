using CertSight.Core.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertSight.Infrastructure.Persistence.Configurations;

internal sealed class DomainMonitorConfiguration : IEntityTypeConfiguration<DomainMonitor>
{
    public void Configure(EntityTypeBuilder<DomainMonitor> builder)
    {
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Kind).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(m => new { m.MonitoredDomainId, m.Kind }).IsUnique();
        builder.HasIndex(m => new { m.IsEnabled, m.NextRunAt });

        builder.HasOne<MonitoredDomain>()
            .WithMany()
            .HasForeignKey(m => new { m.MspAccountId, m.MonitoredDomainId })
            .HasPrincipalKey(d => new { d.MspAccountId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_DomainMonitors_Kind", "\"Kind\" IN ('Ssl', 'Dns', 'Registration', 'Http')");
            t.HasCheckConstraint("CK_DomainMonitors_Interval",
                $"\"IntervalMinutes\" BETWEEN {MonitoringSettings.MinIntervalMinutes} AND {MonitoringSettings.MaxIntervalMinutes}");
            t.HasCheckConstraint("CK_DomainMonitors_Lease",
                "(\"LeaseId\" IS NULL AND \"LeaseExpiresAt\" IS NULL) OR (\"LeaseId\" IS NOT NULL AND \"LeaseExpiresAt\" IS NOT NULL)");
        });
    }
}
