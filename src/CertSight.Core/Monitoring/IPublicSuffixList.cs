namespace CertSight.Core.Monitoring;

/// <summary>Public Suffix List (https://publicsuffix.org), used to find the domain registered with a registry.</summary>
public interface IPublicSuffixList
{
    /// <summary>
    /// Registrable domain of a normalized hostname (e.g. <c>client.co.uk</c> for <c>www.client.co.uk</c>),
    /// or <see langword="null"/> if the hostname is itself a public suffix (e.g. <c>co.uk</c>).
    /// </summary>
    string? GetRegistrableDomain(string hostname);
}
