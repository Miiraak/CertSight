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
        builder.Property(o => o.LegalName).HasMaxLength(Organization.DetailMaxLength);
        builder.Property(o => o.RegistrationNumber).HasMaxLength(Organization.DetailMaxLength);
        builder.Property(o => o.ContactName).HasMaxLength(Organization.DetailMaxLength);
        builder.Property(o => o.ContactEmail).HasMaxLength(EmailAddressValidator.MaxLength);
        builder.Property(o => o.ContactPhone).HasMaxLength(Organization.DetailMaxLength);
        builder.Property(o => o.Website).HasMaxLength(Organization.WebsiteMaxLength);
        builder.Property(o => o.AddressLine1).HasMaxLength(Organization.DetailMaxLength);
        builder.Property(o => o.AddressLine2).HasMaxLength(Organization.DetailMaxLength);
        builder.Property(o => o.PostalCode).HasMaxLength(Organization.DetailMaxLength);
        builder.Property(o => o.City).HasMaxLength(Organization.DetailMaxLength);
        builder.Property(o => o.Country).HasMaxLength(Organization.DetailMaxLength);
        builder.Property(o => o.Notes).HasMaxLength(Organization.NotesMaxLength);

        // Target of tenant-consistent composite foreign keys (MspAccountId, OrganizationId).
        builder.HasAlternateKey(o => new { o.MspAccountId, o.Id });

        builder.HasOne<MspAccount>()
            .WithMany()
            .HasForeignKey(o => o.MspAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
