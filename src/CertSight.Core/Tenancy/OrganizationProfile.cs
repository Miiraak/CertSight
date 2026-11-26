namespace CertSight.Core.Tenancy;

public sealed record OrganizationProfile
{
    public string? LegalName { get; init; }

    public string? RegistrationNumber { get; init; }

    public string? ContactName { get; init; }

    public string? ContactEmail { get; init; }

    public string? ContactPhone { get; init; }

    public string? Website { get; init; }

    public string? AddressLine1 { get; init; }

    public string? AddressLine2 { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    public string? Country { get; init; }

    public string? Notes { get; init; }
}
