namespace CertSight.Web.Security;

public sealed class RegistrationOptions
{
    public const string SectionName = "Registration";

    /// <summary>Allows anyone to create a new MSP account from <c>/Account/Register</c>.</summary>
    public bool Enabled { get; set; } = true;
}
