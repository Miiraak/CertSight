namespace CertSight.Core.Monitoring;

/// <summary>Normalized record such as <c>A 192.0.2.1</c>.</summary>
public sealed record DnsRecord(string Type, string Value)
{
    public override string ToString() => $"{Type} {Value}";
}

public sealed record DnsCheckResult(bool Succeeded, string? Error, IReadOnlyList<DnsRecord> Records)
{
    public static DnsCheckResult Failure(string error) => new(false, error, []);
}

public interface IDnsChecker
{
    Task<DnsCheckResult> CheckAsync(string hostname, CancellationToken cancellationToken);
}
