namespace CertSight.Core.Tenancy;

public sealed class Organization : ITenantOwned
{
    public const int NameMaxLength = 200;

    public Organization(Guid mspAccountId, string name)
    {
        Id = Guid.CreateVersion7();
        MspAccountId = Validate.Id(mspAccountId);
        Name = Validate.Text(name, NameMaxLength);
    }

    public Guid Id { get; private set; }

    public Guid MspAccountId { get; private set; }

    public string Name { get; private set; }

    public void Rename(string name) => Name = Validate.Text(name, NameMaxLength);
}
