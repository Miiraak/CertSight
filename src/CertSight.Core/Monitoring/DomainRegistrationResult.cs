namespace CertSight.Core.Monitoring;

/// <summary>
/// Registration data from RDAP. A date the registry does not publish is <see langword="null"/>:
/// it is shown as unavailable, never estimated.
/// </summary>
public sealed record DomainRegistrationResult(
    bool Succeeded,
    string? Error,
    string? Registrar = null,
    DateTimeOffset? RegisteredAt = null,
    DateTimeOffset? ExpiresAt = null,
    IReadOnlyList<string>? Statuses = null)
{
    public static DomainRegistrationResult Failure(string error) => new(false, error);
}

public interface IDomainRegistrationChecker
{
    Task<DomainRegistrationResult> CheckAsync(string registrableDomain, CancellationToken cancellationToken);
}
