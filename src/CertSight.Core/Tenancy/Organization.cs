namespace CertSight.Core.Tenancy;

public sealed class Organization : ITenantOwned
{
    public const int NameMaxLength = 200;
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

    public string[] NotificationRecipients { get; private set; } = [];

    public void Rename(string name) => Name = Validate.Text(name, NameMaxLength);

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
}
