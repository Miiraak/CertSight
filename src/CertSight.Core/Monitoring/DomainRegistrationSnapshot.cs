using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class DomainRegistrationSnapshot : ITenantOwned
{
    public const int MaxNameServers = 13;
    public const int MaxStatuses = 20;

    private DomainRegistrationSnapshot()
    {
        Statuses = [];
        NameServers = [];
    }

    /// <param name="previous">
    /// Latest successful snapshot of the domain, used to detect a change of registrar or name servers. Data from another protocol
    /// (RDAP and WHOIS name registrars differently) is not compared.
    /// </param>
    public DomainRegistrationSnapshot(
        MonitoredDomain domain, DateTimeOffset checkedAt, DomainRegistrationResult result, DomainRegistrationSnapshot? previous = null)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(result);

        Id = Guid.CreateVersion7();
        MspAccountId = domain.MspAccountId;
        MonitoredDomainId = domain.Id;
        CheckedAt = checkedAt;
        Succeeded = result.Succeeded;
        Error = Truncate(result.Error, SslCertificateSnapshot.TextMaxLength);
        Registrar = Truncate(result.Registrar, SslCertificateSnapshot.TextMaxLength);
        RegisteredAt = result.RegisteredAt;
        ExpiresAt = result.ExpiresAt;
        Statuses = [.. (result.Statuses ?? []).Take(MaxStatuses).Select(s => Truncate(s, SslCertificateSnapshot.ShortTextMaxLength)!)];
        NameServers = [.. DomainRegistrationAnalysis.NormalizeNameServers(result.NameServers ?? []).Take(MaxNameServers)];
        Source = result.Source;
        TransferLocked = result.TransferLocked;

        if (result.Succeeded && previous is { Succeeded: true } && previous.Source == result.Source)
        {
            RegistrarChanged = Registrar is { Length: > 0 } && previous.Registrar is { Length: > 0 }
                && !string.Equals(Registrar.Trim(), previous.Registrar.Trim(), StringComparison.OrdinalIgnoreCase);
            NameServersChanged = NameServers.Length > 0 && previous.NameServers.Length > 0
                && !NameServers.ToHashSet(StringComparer.Ordinal).SetEquals(previous.NameServers);
        }
    }

    public Guid Id { get; private set; }

    public Guid MspAccountId { get; private set; }

    public Guid MonitoredDomainId { get; private set; }

    public DateTimeOffset CheckedAt { get; private set; }

    public bool Succeeded { get; private set; }

    public string? Error { get; private set; }

    public string? Registrar { get; private set; }

    public DateTimeOffset? RegisteredAt { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public string[] Statuses { get; private set; }

    /// <summary>Declared name servers, lower case and sorted.</summary>
    public string[] NameServers { get; private set; }

    public RegistrationSource Source { get; private set; }

    public bool? TransferLocked { get; private set; }

    public bool RegistrarChanged { get; private set; }

    public bool NameServersChanged { get; private set; }

    /// <summary>The registration data, for another domain of the same registrable domain (shared answer).</summary>
    public DomainRegistrationResult ToResult() =>
        new(Succeeded, Error, Registrar, RegisteredAt, ExpiresAt, Statuses, NameServers, Source, TransferLocked);

    private static string? Truncate(string? value, int maxLength) => value is { } text && text.Length > maxLength ? text[..maxLength] : value;
}
