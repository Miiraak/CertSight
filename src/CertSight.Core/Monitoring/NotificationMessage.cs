using CertSight.Core.Tenancy;

namespace CertSight.Core.Monitoring;

public enum NotificationStatus
{
    Pending,
    Retrying,
    Sent,
    Abandoned,
}

public sealed class NotificationMessage : ITenantOwned
{
    public const int SubjectMaxLength = 200;
    public const int BodyMaxLength = 2000;

    /// <summary>Attempts after which a message is abandoned; with the backoff below, about four hours of retries.</summary>
    public const int MaxAttempts = 10;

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
    public NotificationFailure? LastFailure { get; private set; }
    public DateTimeOffset? AbandonedAt { get; private set; }

    public NotificationStatus Status =>
        SentAt is not null ? NotificationStatus.Sent
        : AbandonedAt is not null ? NotificationStatus.Abandoned
        : LastAttemptFailed ? NotificationStatus.Retrying
        : NotificationStatus.Pending;

    public void SetLease(Guid id, DateTimeOffset expiresAt)
    {
        LeaseId = Validate.Id(id);
        LeaseExpiresAt = expiresAt.ToUniversalTime();
    }

    public void MarkSent(DateTimeOffset now)
    {
        SentAt = now.ToUniversalTime();
        LastAttemptFailed = false;
        LastFailure = null;
        LeaseId = null;
        LeaseExpiresAt = null;
    }

    /// <param name="permanent">The server refused the message for good (5xx on the recipient or content): no further attempt.</param>
    public void MarkFailed(DateTimeOffset now, NotificationFailure failure, bool permanent = false)
    {
        AttemptCount++;
        LastAttemptFailed = true;
        LastFailure = failure;
        NextAttemptAt = now.ToUniversalTime().AddMinutes(Math.Min(60, Math.Pow(2, Math.Min(AttemptCount - 1, 6))));
        if (permanent || AttemptCount >= MaxAttempts)
        {
            AbandonedAt = now.ToUniversalTime();
        }

        LeaseId = null;
        LeaseExpiresAt = null;
    }
}
