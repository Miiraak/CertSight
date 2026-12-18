namespace CertSight.Core.Monitoring;

/// <summary>Protocol that provided the registration data.</summary>
public enum RegistrationSource
{
    Rdap,
    Whois,
}

/// <summary>
/// Registration data from RDAP or WHOIS. A date the registry does not publish is <see langword="null"/>:
/// it is shown as unavailable, never estimated.
/// </summary>
/// <param name="TransferLocked">
/// Whether a transfer lock (<c>clientTransferProhibited</c>) is set; <see langword="null"/> when the registry does not use EPP locks.
/// </param>
public sealed record DomainRegistrationResult(
    bool Succeeded,
    string? Error,
    string? Registrar = null,
    DateTimeOffset? RegisteredAt = null,
    DateTimeOffset? ExpiresAt = null,
    IReadOnlyList<string>? Statuses = null,
    IReadOnlyList<string>? NameServers = null,
    RegistrationSource Source = RegistrationSource.Rdap,
    bool? TransferLocked = null)
{
    public static DomainRegistrationResult Failure(string error) => new(false, error);
}

public interface IDomainRegistrationChecker
{
    /// <param name="checkOptions">Only <see cref="AnalysisOptions.Registration"/> options are read.</param>
    Task<DomainRegistrationResult> CheckAsync(string registrableDomain, AnalysisOptions checkOptions, CancellationToken cancellationToken);
}
