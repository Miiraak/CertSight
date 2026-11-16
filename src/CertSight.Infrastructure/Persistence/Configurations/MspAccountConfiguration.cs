using CertSight.Core.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertSight.Infrastructure.Persistence.Configurations;

internal sealed class MspAccountConfiguration : IEntityTypeConfiguration<MspAccount>
{
    public void Configure(EntityTypeBuilder<MspAccount> builder)
    {
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Name).HasMaxLength(MspAccount.NameMaxLength);
    }
}
