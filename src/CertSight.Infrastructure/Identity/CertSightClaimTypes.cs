namespace CertSight.Infrastructure.Identity;

public static class CertSightClaimTypes
{
    public const string MspAccountId = "certsight:msp_account_id";

    /// <summary>Present (value <c>true</c>) while the user must replace a password chosen by an administrator.</summary>
    public const string MustChangePassword = "certsight:must_change_password";
}
