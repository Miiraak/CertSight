using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public sealed class NotificationMessage : ITenantOwned
{
    public const int SubjectMaxLength = 200;
    public const int BodyMaxLength = 2000;

    private NotificationMessage()
    {
        Recipient = "";
        Subject = "";
        Body = "";
    }

    public NotificationMessage(Guid mspAccountId, Guid? organizationId, string recipient, string subject, string body, DateTimeOffset now)
        : this()
    {
        Id = Guid.CreateVersion7();
        MspAccountId = Validate.Id(mspAccountId);
        OrganizationId = organizationId is null ? null : Validate.Id(organizationId.Value);
        Recipient = Validate.Text(recipient, EmailAddressValidator.MaxLength);
        if (!EmailAddressValidator.IsValid(Recipient))
        {
            throw new ArgumentException("Invalid notification recipient.", nameof(recipient));
        }

        Subject = Validate.Text(subject, SubjectMaxLength);
        Body = Validate.Text(body, BodyMaxLength);
        CreatedAt = now.ToUniversalTime();
        NextAttemptAt = CreatedAt;
    }

    public Guid Id { get; private set; }
    public Guid MspAccountId { get; private set; }
    public Guid? OrganizationId { get; private set; }
    public string Recipient { get; private set; }
    public string Subject { get; private set; }
    public string Body { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public int AttemptCount { get; private set; }
    public Guid? LeaseId { get; private set; }
    public DateTimeOffset? LeaseExpiresAt { get; private set; }
    public bool LastAttemptFailed { get; private set; }

    public void SetLease(Guid id, DateTimeOffset expiresAt)
    {
        LeaseId = Validate.Id(id);
        LeaseExpiresAt = expiresAt.ToUniversalTime();
    }

    public void MarkSent(DateTimeOffset now)
    {
        SentAt = now.ToUniversalTime();
        LastAttemptFailed = false;
        LeaseId = null;
        LeaseExpiresAt = null;
    }

    public void MarkFailed(DateTimeOffset now)
    {
        AttemptCount++;
        LastAttemptFailed = true;
        NextAttemptAt = now.ToUniversalTime().AddMinutes(Math.Min(60, Math.Pow(2, Math.Min(AttemptCount - 1, 6))));
        LeaseId = null;
        LeaseExpiresAt = null;
    }
}
