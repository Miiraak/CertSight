using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertSight.Infrastructure.Persistence.Configurations;

internal sealed class SmtpSettingsConfiguration : IEntityTypeConfiguration<SmtpSettings>
{
    public void Configure(EntityTypeBuilder<SmtpSettings> builder)
    {
        builder.HasKey(s => s.MspAccountId);
        builder.Property(s => s.Host).HasMaxLength(SmtpSettings.HostMaxLength);
        builder.Property(s => s.Sender).HasMaxLength(EmailAddressValidator.MaxLength);
        builder.Property(s => s.SenderName).HasMaxLength(SmtpSettings.SenderNameMaxLength);
        builder.Property(s => s.Username).HasMaxLength(SmtpSettings.UsernameMaxLength);
        builder.Property(s => s.ProtectedPassword).HasMaxLength(SmtpSettings.ProtectedPasswordMaxLength);
        builder.Property(s => s.Security).HasConversion<string>().HasMaxLength(20);
        builder.HasOne<MspAccount>().WithMany().HasForeignKey(s => s.MspAccountId).OnDelete(DeleteBehavior.Cascade);
    }
}
