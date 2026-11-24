using System.Net.Mail;

namespace CertSight.Core.Tenancy;

public static class EmailAddressValidator
{
    public const int MaxLength = 254;

    public static bool IsValid(string address) =>
        address.Length is > 0 and <= MaxLength
        && !address.Any(char.IsWhiteSpace)
        && MailAddress.TryCreate(address, out var parsed)
        && string.Equals(parsed.Address, address, StringComparison.OrdinalIgnoreCase)
        && parsed.DisplayName.Length == 0;
}
