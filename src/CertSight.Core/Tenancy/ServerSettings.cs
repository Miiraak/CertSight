namespace CertSight.Core.Tenancy;

/// <summary>
/// Settings of the whole installation, shared by every MSP account; a single row, changed from the server console.
/// </summary>
public sealed class ServerSettings
{
    public const int SingletonId = 1;

    public int Id { get; private set; } = SingletonId;

    /// <summary>
    /// Once the first MSP account exists, allows anyone to create further MSP accounts from the sign-in page.
    /// Off by default: the first account (owner of the installation) creates the other users itself.
    /// </summary>
    public bool PublicRegistrationEnabled { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public void SetPublicRegistration(bool enabled, DateTimeOffset now)
    {
        PublicRegistrationEnabled = enabled;
        UpdatedAt = now.ToUniversalTime();
    }
}
