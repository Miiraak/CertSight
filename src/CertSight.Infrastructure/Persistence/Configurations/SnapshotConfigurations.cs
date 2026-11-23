using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertSight.Infrastructure.Persistence.Configurations;

internal sealed class SslCertificateSnapshotConfiguration : IEntityTypeConfiguration<SslCertificateSnapshot>
{
    public void Configure(EntityTypeBuilder<SslCertificateSnapshot> builder)
    {
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Error).HasMaxLength(SslCertificateSnapshot.TextMaxLength);
        builder.Property(s => s.Subject).HasMaxLength(SslCertificateSnapshot.TextMaxLength);
        builder.Property(s => s.Issuer).HasMaxLength(SslCertificateSnapshot.TextMaxLength);
        builder.Property(s => s.ChainStatus).HasMaxLength(SslCertificateSnapshot.TextMaxLength);
        builder.Property(s => s.Thumbprint).HasMaxLength(SslCertificateSnapshot.ThumbprintLength);

        builder.HasIndex(s => new { s.MonitoredDomainId, s.CheckedAt });

        builder.HasOne<MonitoredDomain>()
            .WithMany()
            .HasForeignKey(s => new { s.MspAccountId, s.MonitoredDomainId })
            .HasPrincipalKey(d => new { d.MspAccountId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DnsRecordSnapshotConfiguration : IEntityTypeConfiguration<DnsRecordSnapshot>
{
    public void Configure(EntityTypeBuilder<DnsRecordSnapshot> builder)
    {
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Error).HasMaxLength(SslCertificateSnapshot.TextMaxLength);
        builder.Property(s => s.Fingerprint).HasMaxLength(SslCertificateSnapshot.ThumbprintLength);

        builder.HasIndex(s => new { s.MonitoredDomainId, s.CheckedAt });

        builder.HasOne<MonitoredDomain>()
            .WithMany()
            .HasForeignKey(s => new { s.MspAccountId, s.MonitoredDomainId })
            .HasPrincipalKey(d => new { d.MspAccountId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DomainRegistrationSnapshotConfiguration : IEntityTypeConfiguration<DomainRegistrationSnapshot>
{
    public void Configure(EntityTypeBuilder<DomainRegistrationSnapshot> builder)
    {
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Error).HasMaxLength(SslCertificateSnapshot.TextMaxLength);
        builder.Property(s => s.Registrar).HasMaxLength(SslCertificateSnapshot.TextMaxLength);

        builder.HasIndex(s => new { s.MonitoredDomainId, s.CheckedAt });

        builder.HasOne<MonitoredDomain>()
            .WithMany()
            .HasForeignKey(s => new { s.MspAccountId, s.MonitoredDomainId })
            .HasPrincipalKey(d => new { d.MspAccountId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class MonitoringSettingsConfiguration : IEntityTypeConfiguration<MonitoringSettings>
{
    public void Configure(EntityTypeBuilder<MonitoringSettings> builder)
    {
        builder.HasKey(s => s.MspAccountId);
        builder.Ignore(s => s.CheckInterval);
        builder.Ignore(s => s.EnabledKinds);

        builder.HasOne<MspAccount>()
            .WithMany()
            .HasForeignKey(s => s.MspAccountId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class WorkerHeartbeatConfiguration : IEntityTypeConfiguration<WorkerHeartbeat>
{
    public void Configure(EntityTypeBuilder<WorkerHeartbeat> builder)
    {
        builder.HasKey(h => h.Name);
        builder.Property(h => h.Name).HasMaxLength(50);
        builder.Property(h => h.LastError).HasMaxLength(WorkerHeartbeat.ErrorMaxLength);
    }
}
