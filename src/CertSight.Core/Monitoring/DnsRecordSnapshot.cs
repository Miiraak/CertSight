using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class DnsRecordSnapshot : ITenantOwned
{
    private DnsRecordSnapshot()
    {
        Records = [];
        Changes = [];
        FailedTypes = [];
        NameServers = [];
    }

    /// <param name="previousFingerprint">
    /// Fingerprint of the previous successful check; <see langword="null"/> for the first one or for a snapshot recorded in an older
    /// format, which is a baseline and is not compared.
    /// </param>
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
        FailedTypes = [.. result.FailedTypes.Distinct().Order(StringComparer.Ordinal)];

        // A type that could not be read keeps its previous records, so that it is not reported as deleted.
        var carried = (previousRecords ?? []).Select(DnsRecordSet.Parse).Where(r => FailedTypes.Contains(r.Type, StringComparer.Ordinal));
        Records = DnsRecordSet.Normalize(result.Records.Concat(carried));
        Fingerprint = result.Succeeded ? DnsRecordSet.Fingerprint(Records) : null;
        Changes = result.Succeeded && previousRecords is not null && previousFingerprint is not null && previousFingerprint != Fingerprint
            ? [.. DnsRecordSet.Diff(previousRecords, Records).Where(c => !domain.IgnoreAddressChanges || !DnsRecordSet.IsAddressChange(c))]
            : [];
        SoaSerial = result.SoaSerial;
        DanglingCnameTarget = Truncate(result.DanglingCnameTarget);
        Dnssec = result.Dnssec;
        Mail = result.Mail;
        NameServers = [.. result.NameServers.Take(MaxNameServers)];
    }

    public const int MaxNameServers = 8;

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

    /// <summary>Record types that could not be read during this check.</summary>
    public string[] FailedTypes { get; private set; }

    public long? SoaSerial { get; private set; }

    public string? DanglingCnameTarget { get; private set; }

    public DnssecStatus Dnssec { get; private set; }

    public MailSecurity? Mail { get; private set; }

    public List<NameServerResult> NameServers { get; private set; }

    private static string? Truncate(string? value) =>
        value is { Length: > SslCertificateSnapshot.TextMaxLength } ? value[..SslCertificateSnapshot.TextMaxLength] : value;
}
