using System.Globalization;
using System.Net;

namespace CertSight.Core.Monitoring;

public enum HostnameError
{
    Required,
    IpAddress,
    InvalidLabel,
    TooLong,
    MissingDot,
    PublicSuffix,
}

public sealed record HostnameValidationResult(string? Hostname, string? RegistrableDomain, HostnameError? Error)
{
    public bool IsValid => Error is null;
}

/// <summary>Normalizes and validates the hostname of a monitored domain (docs/security.md §3.1).</summary>
public static class HostnameValidator
{
    public const int MaxLength = 253;
    private const int MaxLabelLength = 63;

    // Full stop and its UTS #46 equivalents: ideographic, full-width and half-width ideographic.
    private static readonly char[] _labelSeparators = ['.', '\u3002', '\uFF0E', '\uFF61'];

    /// <summary>IDN to punycode, lower case, without trailing dot; then the rules of docs/security.md §3.1.</summary>
    public static HostnameValidationResult Validate(string? input, IPublicSuffixList publicSuffixList)
    {
        ArgumentNullException.ThrowIfNull(publicSuffixList);
        if (string.IsNullOrWhiteSpace(input))
        {
            return Invalid(HostnameError.Required);
        }

        var name = input.Trim();
        if (_labelSeparators.Contains(name[^1]))
        {
            name = name[..^1];
        }

        if (IsIpAddress(name))
        {
            return Invalid(HostnameError.IpAddress);
        }

        string hostname;
        try
        {
            // Label by label: on a whole name, IdnMapping reports an encoded length above 253 like an invalid label.
            // Not thread-safe: one instance per call. STD3 rules allow letters, digits and hyphens only.
            var idn = new IdnMapping { UseStd3AsciiRules = true };
            hostname = string.Join('.', name.Split(_labelSeparators).Select(label => idn.GetAscii(label))).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return Invalid(HostnameError.InvalidLabel);
        }

        // Full-width digits and dots become an address once mapped.
        if (IsIpAddress(hostname))
        {
            return Invalid(HostnameError.IpAddress);
        }

        if (hostname.Length > MaxLength)
        {
            return Invalid(HostnameError.TooLong);
        }

        var labels = hostname.Split('.');
        if (!labels.All(IsValidLabel) || labels[^1].All(char.IsAsciiDigit))
        {
            return Invalid(HostnameError.InvalidLabel);
        }

        if (labels.Length < 2)
        {
            return Invalid(HostnameError.MissingDot);
        }

        var registrableDomain = publicSuffixList.GetRegistrableDomain(hostname);
        return registrableDomain is null
            ? Invalid(HostnameError.PublicSuffix)
            : new HostnameValidationResult(hostname, registrableDomain, null);
    }

    private static bool IsIpAddress(string name) =>
        IPAddress.TryParse(name.StartsWith('[') && name.EndsWith(']') ? name[1..^1] : name, out _);

    private static bool IsValidLabel(string label) =>
        label.Length is > 0 and <= MaxLabelLength
        && label[0] != '-'
        && label[^1] != '-'
        && label.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    private static HostnameValidationResult Invalid(HostnameError error) => new(null, null, error);
}
