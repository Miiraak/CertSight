using CertSight.Core.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertSight.Infrastructure.Persistence.Configurations;

internal sealed class OrganizationConfiguration : IEntityTypeConfiguration<Organization>
{
    public void Configure(EntityTypeBuilder<Organization> builder)
    {
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Name).HasMaxLength(Organization.NameMaxLength);

        // Target of tenant-consistent composite foreign keys (MspAccountId, OrganizationId).
        builder.HasAlternateKey(o => new { o.MspAccountId, o.Id });

        builder.HasOne<MspAccount>()
            .WithMany()
            .HasForeignKey(o => o.MspAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
