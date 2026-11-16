using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertSight.Infrastructure.Persistence.Configurations;

internal sealed class MonitoredDomainConfiguration : IEntityTypeConfiguration<MonitoredDomain>
{
    public void Configure(EntityTypeBuilder<MonitoredDomain> builder)
    {
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Hostname).HasMaxLength(MonitoredDomain.HostnameMaxLength);
        builder.Property(d => d.RegistrableDomain).HasMaxLength(MonitoredDomain.HostnameMaxLength);

        builder.HasIndex(d => new { d.OrganizationId, d.Hostname, d.Port }).IsUnique();

        // Composite key guarantees that the domain and its organization belong to the same MSP account.
        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(d => new { d.MspAccountId, d.OrganizationId })
            .HasPrincipalKey(o => new { o.MspAccountId, o.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
