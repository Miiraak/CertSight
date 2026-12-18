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
        builder.Property(s => s.TlsProtocol).HasMaxLength(20);
        builder.Property(s => s.CipherSuite).HasMaxLength(SslCertificateSnapshot.ShortTextMaxLength);
        builder.Property(s => s.KeyAlgorithm).HasMaxLength(SslCertificateSnapshot.ShortTextMaxLength);
        builder.Property(s => s.SignatureAlgorithm).HasMaxLength(SslCertificateSnapshot.ShortTextMaxLength);
        builder.OwnsMany(s => s.Chain, chain => chain.ToJson());
        builder.OwnsMany(s => s.Endpoints, endpoints => endpoints.ToJson());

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
        builder.Property(s => s.DanglingCnameTarget).HasMaxLength(SslCertificateSnapshot.TextMaxLength);
        builder.Property(s => s.Dnssec).HasConversion<string>().HasMaxLength(20);
        builder.OwnsOne(s => s.Mail, mail =>
        {
            mail.ToJson();
            mail.OwnsMany(m => m.Dkim);
        });
        builder.OwnsMany(s => s.NameServers, nameServers => nameServers.ToJson());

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
        builder.Property(s => s.Source).HasConversion<string>().HasMaxLength(10);

        builder.HasIndex(s => new { s.MonitoredDomainId, s.CheckedAt });

        builder.HasOne<MonitoredDomain>()
            .WithMany()
            .HasForeignKey(s => new { s.MspAccountId, s.MonitoredDomainId })
            .HasPrincipalKey(d => new { d.MspAccountId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class HttpCheckSnapshotConfiguration : IEntityTypeConfiguration<HttpCheckSnapshot>
{
    public void Configure(EntityTypeBuilder<HttpCheckSnapshot> builder)
    {
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Error).HasMaxLength(SslCertificateSnapshot.TextMaxLength);
        builder.Property(s => s.FinalUrl).HasMaxLength(HttpRedirect.LocationMaxLength);
        builder.Property(s => s.StrictTransportSecurity).HasMaxLength(HttpCheckSnapshot.HeaderMaxLength);
        builder.Property(s => s.ContentSecurityPolicy).HasMaxLength(HttpCheckSnapshot.HeaderMaxLength);
        builder.Property(s => s.ContentTypeOptions).HasMaxLength(HttpCheckSnapshot.HeaderMaxLength);
        builder.Property(s => s.ReferrerPolicy).HasMaxLength(HttpCheckSnapshot.HeaderMaxLength);
        builder.Property(s => s.FrameOptions).HasMaxLength(HttpCheckSnapshot.HeaderMaxLength);
        builder.OwnsMany(s => s.Redirects, redirects => redirects.ToJson());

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
        builder.Property(h => h.Host).HasMaxLength(WorkerHeartbeat.TextMaxLength);
        builder.Property(h => h.Version).HasMaxLength(WorkerHeartbeat.TextMaxLength);
    }
}

internal sealed class WorkerControlConfiguration : IEntityTypeConfiguration<WorkerControl>
{
    public void Configure(EntityTypeBuilder<WorkerControl> builder)
    {
        builder.HasKey(c => c.Name);
        builder.Property(c => c.Name).HasMaxLength(50);
    }
}

internal sealed class AlertConfiguration : IEntityTypeConfiguration<Alert>
{
    public void Configure(EntityTypeBuilder<Alert> builder)
    {
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Type).HasConversion<string>().HasMaxLength(30);
        builder.Property(a => a.Severity).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.State).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Message).HasMaxLength(Alert.MessageMaxLength);
        builder.Ignore(a => a.IsResolved);

        // One unresolved alert per domain and type: concurrent checks cannot create duplicates.
        builder.HasIndex(a => new { a.MonitoredDomainId, a.Type })
            .IsUnique()
            .HasFilter("\"State\" <> 'Resolved'");
        builder.HasIndex(a => new { a.MspAccountId, a.State });

        builder.HasOne<MonitoredDomain>()
            .WithMany()
            .HasForeignKey(a => new { a.MspAccountId, a.MonitoredDomainId })
            .HasPrincipalKey(d => new { d.MspAccountId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ServerSettingsConfiguration : IEntityTypeConfiguration<ServerSettings>
{
    public void Configure(EntityTypeBuilder<ServerSettings> builder)
    {
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.ToTable(t => t.HasCheckConstraint("CK_ServerSettings_Singleton", $"\"Id\" = {ServerSettings.SingletonId}"));
    }
}
