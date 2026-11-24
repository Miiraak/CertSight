namespace CertSight.Web.Security;

public sealed class RegistrationOptions
{
    public const string SectionName = "Registration";

    /// <summary>
    /// Allows <c>/Account/Register</c>: creation of the first MSP account, then of further ones when the server
    /// administrator opens public registration. <c>false</c> closes the page whatever the server console says.
    /// </summary>
    public bool Enabled { get; set; } = true;
}
