using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertSight.Infrastructure.Persistence.Configurations;

internal sealed class NotificationMessageConfiguration : IEntityTypeConfiguration<NotificationMessage>
{
    public void Configure(EntityTypeBuilder<NotificationMessage> builder)
    {
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Recipient).HasMaxLength(EmailAddressValidator.MaxLength);
        builder.Property(m => m.Subject).HasMaxLength(NotificationMessage.SubjectMaxLength);
        builder.Property(m => m.Body).HasMaxLength(NotificationMessage.BodyMaxLength);
        builder.Property(m => m.LastFailure).HasConversion<string>().HasMaxLength(30);
        builder.HasIndex(m => new { m.SentAt, m.NextAttemptAt });
        builder.HasOne<MspAccount>().WithMany().HasForeignKey(m => m.MspAccountId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Organization>().WithMany().HasForeignKey(m => new { m.MspAccountId, m.OrganizationId })
            .HasPrincipalKey(o => new { o.MspAccountId, o.Id }).OnDelete(DeleteBehavior.Cascade);
        builder.ToTable(t => t.HasCheckConstraint("CK_NotificationMessages_Lease",
            "(\"LeaseId\" IS NULL AND \"LeaseExpiresAt\" IS NULL) OR (\"LeaseId\" IS NOT NULL AND \"LeaseExpiresAt\" IS NOT NULL)"));
    }
}
