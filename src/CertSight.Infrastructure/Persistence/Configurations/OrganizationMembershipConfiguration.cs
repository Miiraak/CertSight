using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertSight.Infrastructure.Persistence.Configurations;

internal sealed class OrganizationMembershipConfiguration : IEntityTypeConfiguration<OrganizationMembership>
{
    public void Configure(EntityTypeBuilder<OrganizationMembership> builder)
    {
        builder.HasKey(m => new { m.AppUserId, m.OrganizationId });

        // Composite keys guarantee that the user and the organization belong to the same MSP account.
        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(m => new { m.MspAccountId, m.AppUserId })
            .HasPrincipalKey(u => new { u.MspAccountId, u.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(m => new { m.MspAccountId, m.OrganizationId })
            .HasPrincipalKey(o => new { o.MspAccountId, o.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
