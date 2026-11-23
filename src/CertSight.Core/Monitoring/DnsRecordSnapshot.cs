using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class DnsRecordSnapshot : ITenantOwned
{
    private DnsRecordSnapshot()
    {
        Records = [];
        Changes = [];
    }

    /// <param name="previousFingerprint">Fingerprint of the previous successful check, or <see langword="null"/> for the first one.</param>
    public DnsRecordSnapshot(
        MonitoredDomain domain, DateTimeOffset checkedAt, DnsCheckResult result, IReadOnlyList<string>? previousRecords, string? previousFingerprint)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(result);

        Id = Guid.CreateVersion7();
        MspAccountId = domain.MspAccountId;
        MonitoredDomainId = domain.Id;
        CheckedAt = checkedAt;
        Succeeded = result.Succeeded;
        Error = result.Error is { Length: > SslCertificateSnapshot.TextMaxLength } e ? e[..SslCertificateSnapshot.TextMaxLength] : result.Error;
        Records = DnsRecordSet.Normalize(result.Records);
        Fingerprint = result.Succeeded ? DnsRecordSet.Fingerprint(Records) : null;
        Changes = result.Succeeded && previousRecords is not null && previousFingerprint != Fingerprint
            ? DnsRecordSet.Diff(previousRecords, Records)
            : [];
    }

    public Guid Id { get; private set; }

    public Guid MspAccountId { get; private set; }

    public Guid MonitoredDomainId { get; private set; }

    public DateTimeOffset CheckedAt { get; private set; }

    public bool Succeeded { get; private set; }

    public string? Error { get; private set; }

    /// <summary>Normalized, sorted records (<c>A 192.0.2.1</c>).</summary>
    public string[] Records { get; private set; }

    public string? Fingerprint { get; private set; }

    /// <summary>Added (<c>+</c>) and removed (<c>-</c>) records since the previous successful check. A change is not an anomaly.</summary>
    public string[] Changes { get; private set; }

    public bool HasChanges => Changes.Length > 0;
}
