namespace CertSight.Core.Tenancy;

public sealed class MspAccount
{
    public const int NameMaxLength = 200;

    public MspAccount(string name, DateTimeOffset createdAt)
    {
        Id = Guid.CreateVersion7();
        Name = Validate.Text(name, NameMaxLength);
        CreatedAt = createdAt.ToUniversalTime();
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void Rename(string name) => Name = Validate.Text(name, NameMaxLength);
}
