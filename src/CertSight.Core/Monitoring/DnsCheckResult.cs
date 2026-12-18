namespace CertSight.Core.Monitoring;

/// <summary>Normalized record such as <c>A 192.0.2.1</c>.</summary>
public sealed record DnsRecord(string Type, string Value)
{
    public override string ToString() => $"{Type} {Value}";
}

/// <summary>DNSSEC state of the registrable domain.</summary>
public enum DnssecStatus
{
    /// <summary>Not determined (query failed or snapshot taken before the analysis).</summary>
    Unknown,

    /// <summary>No DS record: the delegation is not signed.</summary>
    NotSigned,

    /// <summary>Signed delegation validated by the resolver (AD bit).</summary>
    Valid,

    /// <summary>Signed delegation, but the resolver does not validate: the signatures could not be checked.</summary>
    Unverified,

    /// <summary>Signed delegation that the validating resolver rejects (SERVFAIL).</summary>
    Broken,
}

/// <param name="FailedTypes">Record types that could not be read; their previous records are kept instead of being reported as deleted.</param>
public sealed record DnsCheckResult(bool Succeeded, string? Error, IReadOnlyList<DnsRecord> Records)
{
    public IReadOnlyList<string> FailedTypes { get; init; } = [];

    /// <summary>Serial number of the zone (SOA of the registrable domain); kept out of <see cref="Records"/> to avoid noise.</summary>
    public long? SoaSerial { get; init; }

    /// <summary>Target of a CNAME that does not resolve (subdomain takeover risk).</summary>
    public string? DanglingCnameTarget { get; init; }

    public DnssecStatus Dnssec { get; init; }

    /// <summary>E-mail security records of the registrable domain; <see langword="null"/> when not read.</summary>
    public MailSecurity? Mail { get; init; }

    /// <summary>Answers of the authoritative servers; empty unless <see cref="AnalysisOptions.DnsAuthoritative"/> is enabled.</summary>
    public IReadOnlyList<NameServerResult> NameServers { get; init; } = [];

    public static DnsCheckResult Failure(string error) => new(false, error, []);
}

/// <summary>SPF, DMARC, DKIM, MTA-STS and TLS-RPT records of a registrable domain.</summary>
public sealed class MailSecurity
{
    public const int TextMaxLength = 1000;

    public MailSecurity(bool hasMx, IReadOnlyList<string> spfRecords, int? spfLookups, string? dmarc, string? mtaSts, string? tlsRpt, IReadOnlyList<DkimKey> dkim)
    {
        HasMx = hasMx;
        SpfRecords = [.. spfRecords.Take(5).Select(Truncate)];
        SpfLookups = spfLookups;
        Dmarc = TruncateOrNull(dmarc);
        MtaSts = TruncateOrNull(mtaSts);
        TlsRpt = TruncateOrNull(tlsRpt);
        Dkim = [.. dkim.Take(MonitoredDomain.MaxDkimSelectors)];
    }

    private MailSecurity()
    {
        SpfRecords = [];
        Dkim = [];
    }

    public bool HasMx { get; private set; }

    /// <summary>TXT records starting with <c>v=spf1</c>; more than one is an error.</summary>
    public string[] SpfRecords { get; private set; }

    /// <summary>DNS lookups needed to evaluate SPF (limit: 10); <see langword="null"/> when not counted.</summary>
    public int? SpfLookups { get; private set; }

    public string? Dmarc { get; private set; }

    public string? MtaSts { get; private set; }

    public string? TlsRpt { get; private set; }

    public List<DkimKey> Dkim { get; private set; }

    private static string Truncate(string value) => value.Length > TextMaxLength ? value[..TextMaxLength] : value;

    private static string? TruncateOrNull(string? value) => value is null ? null : Truncate(value);
}

/// <summary>DKIM key published under <c>selector._domainkey</c>.</summary>
public sealed class DkimKey
{
    public DkimKey(string selector, bool found, bool revoked, int? keyBits)
    {
        Selector = selector;
        Found = found;
        Revoked = revoked;
        KeyBits = keyBits;
    }

    public string Selector { get; private set; }

    public bool Found { get; private set; }

    /// <summary>Published with an empty <c>p=</c> tag.</summary>
    public bool Revoked { get; private set; }

    public int? KeyBits { get; private set; }
}

/// <summary>SOA answer of one authoritative server of the zone.</summary>
public sealed class NameServerResult
{
    public NameServerResult(string name, string? address, long? serial, string? error)
    {
        Name = name;
        Address = address;
        Serial = serial;
        Error = error is { Length: > 300 } e ? e[..300] : error;
    }

    public string Name { get; private set; }

    public string? Address { get; private set; }

    public long? Serial { get; private set; }

    public string? Error { get; private set; }
}

/// <summary>Analyses of one DNS check.</summary>
public sealed record DnsCheckOptions(AnalysisOptions Analyses = AnalysisOptions.None, IReadOnlyList<string>? DkimSelectors = null)
{
    public static DnsCheckOptions Default { get; } = new();
}

public interface IDnsChecker
{
    /// <param name="registrableDomain">Zone apex used for SOA, DNSSEC and e-mail security records.</param>
    Task<DnsCheckResult> CheckAsync(string hostname, string registrableDomain, DnsCheckOptions checkOptions, CancellationToken cancellationToken);
}
