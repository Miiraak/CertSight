namespace CertSight.Core.Tenancy;

public sealed class Organization : ITenantOwned
{
    public const int NameMaxLength = 200;
    public const int DetailMaxLength = 200;
    public const int WebsiteMaxLength = 2048;
    public const int NotesMaxLength = 4000;
    public const int MaxNotificationRecipients = 50;
    public const int NotificationRecipientMaxLength = EmailAddressValidator.MaxLength;

    public Organization(Guid mspAccountId, string name)
    {
        Id = Guid.CreateVersion7();
        MspAccountId = Validate.Id(mspAccountId);
        Name = Validate.Text(name, NameMaxLength);
    }

    public Guid Id { get; private set; }

    public Guid MspAccountId { get; private set; }

    public string Name { get; private set; }

    public string? LegalName { get; private set; }

    public string? RegistrationNumber { get; private set; }

    public string? ContactName { get; private set; }

    public string? ContactEmail { get; private set; }

    public string? ContactPhone { get; private set; }

    public string? Website { get; private set; }

    public string? AddressLine1 { get; private set; }

    public string? AddressLine2 { get; private set; }

    public string? PostalCode { get; private set; }

    public string? City { get; private set; }

    public string? Country { get; private set; }

    public string? Notes { get; private set; }

    public string[] NotificationRecipients { get; private set; } = [];

    public void Rename(string name) => Name = Validate.Text(name, NameMaxLength);

    public static bool IsValidWebsite(string website) =>
        Uri.TryCreate(website, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && string.IsNullOrEmpty(uri.UserInfo);

    public void SetProfile(OrganizationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var legalName = OptionalText(profile.LegalName, DetailMaxLength);
        var registrationNumber = OptionalText(profile.RegistrationNumber, DetailMaxLength);
        var contactName = OptionalText(profile.ContactName, DetailMaxLength);
        var contactEmail = OptionalText(profile.ContactEmail, EmailAddressValidator.MaxLength);
        var contactPhone = OptionalText(profile.ContactPhone, DetailMaxLength);
        var website = OptionalText(profile.Website, WebsiteMaxLength);
        var addressLine1 = OptionalText(profile.AddressLine1, DetailMaxLength);
        var addressLine2 = OptionalText(profile.AddressLine2, DetailMaxLength);
        var postalCode = OptionalText(profile.PostalCode, DetailMaxLength);
        var city = OptionalText(profile.City, DetailMaxLength);
        var country = OptionalText(profile.Country, DetailMaxLength);
        var notes = OptionalText(profile.Notes, NotesMaxLength);

        if (contactEmail is not null && !EmailAddressValidator.IsValid(contactEmail))
        {
            throw new ArgumentException("The contact email address is invalid.", nameof(profile));
        }

        if (website is not null && !IsValidWebsite(website))
        {
            throw new ArgumentException("The website must be an HTTP or HTTPS URL without credentials.", nameof(profile));
        }

        LegalName = legalName;
        RegistrationNumber = registrationNumber;
        ContactName = contactName;
        ContactEmail = contactEmail;
        ContactPhone = contactPhone;
        Website = website;
        AddressLine1 = addressLine1;
        AddressLine2 = addressLine2;
        PostalCode = postalCode;
        City = city;
        Country = country;
        Notes = notes;
    }

    public bool TrySetNotificationRecipients(IEnumerable<string> recipients)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var recipient in recipients)
        {
            var address = recipient.Trim();
            if (address.Length == 0)
            {
                continue;
            }

            if (!EmailAddressValidator.IsValid(address))
            {
                return false;
            }

            addresses.Add(address);
            if (addresses.Count > MaxNotificationRecipients)
            {
                return false;
            }
        }

        NotificationRecipients = [.. addresses.Order(StringComparer.OrdinalIgnoreCase)];
        return true;
    }

    private static string? OptionalText(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : Validate.Text(value, maxLength);
}
