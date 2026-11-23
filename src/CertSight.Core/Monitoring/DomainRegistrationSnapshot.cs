using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class DomainRegistrationSnapshot : ITenantOwned
{
    private DomainRegistrationSnapshot()
    {
        Statuses = [];
    }

    public DomainRegistrationSnapshot(MonitoredDomain domain, DateTimeOffset checkedAt, DomainRegistrationResult result)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(result);

        Id = Guid.CreateVersion7();
        MspAccountId = domain.MspAccountId;
        MonitoredDomainId = domain.Id;
        CheckedAt = checkedAt;
        Succeeded = result.Succeeded;
        Error = Truncate(result.Error);
        Registrar = Truncate(result.Registrar);
        RegisteredAt = result.RegisteredAt;
        ExpiresAt = result.ExpiresAt;
        Statuses = [.. result.Statuses ?? []];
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

    private static string? Truncate(string? value) =>
        value is { Length: > SslCertificateSnapshot.TextMaxLength } ? value[..SslCertificateSnapshot.TextMaxLength] : value;
}
