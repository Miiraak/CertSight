using System.Security.Cryptography;
using System.Text;

namespace CertSight.Core.Monitoring;

/// <summary>Sorted, de-duplicated record lines, comparable between two checks.</summary>
public static class DnsRecordSet
{
    public static string[] Normalize(IEnumerable<DnsRecord> records) =>
        records.Select(r => $"{r.Type.ToUpperInvariant()} {r.Value.Trim().TrimEnd('.').ToLowerInvariant()}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

    public static string Fingerprint(IReadOnlyList<string> normalized) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', normalized))));

    /// <summary>Reads back a normalized line (<c>TYPE value</c>).</summary>
    public static DnsRecord Parse(string line)
    {
        var space = line.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? new(line, "") : new(line[..space], line[(space + 1)..]);
    }

    public static bool IsAddressChange(string change) =>
        change.StartsWith("+ A ", StringComparison.Ordinal) || change.StartsWith("- A ", StringComparison.Ordinal)
        || change.StartsWith("+ AAAA ", StringComparison.Ordinal) || change.StartsWith("- AAAA ", StringComparison.Ordinal);

    /// <summary>Changes from <paramref name="previous"/> to <paramref name="current"/>: <c>+ A 1.2.3.4</c> / <c>- NS ns1.x</c>.</summary>
    public static string[] Diff(IReadOnlyList<string> previous, IReadOnlyList<string> current) =>
        [.. current.Except(previous, StringComparer.Ordinal).Select(r => "+ " + r),
         .. previous.Except(current, StringComparer.Ordinal).Select(r => "- " + r)];
}
