using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertSight.Infrastructure.Persistence.Configurations;

internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        builder.Property(u => u.Id).ValueGeneratedNever();

        // Target of tenant-consistent composite foreign keys (MspAccountId, AppUserId).
        builder.HasAlternateKey(u => new { u.MspAccountId, u.Id });

        builder.HasOne<MspAccount>()
            .WithMany()
            .HasForeignKey(u => u.MspAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
