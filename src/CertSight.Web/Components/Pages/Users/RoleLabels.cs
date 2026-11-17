using CertSight.Core.Tenancy;

namespace CertSight.Web.Components.Pages.Users;

internal static class RoleLabels
{
    public static string For(string? role) => role switch
    {
        Roles.MspAdmin => "Administrateur MSP",
        Roles.MspOperator => "Opérateur MSP",
        Roles.ClientUser => "Utilisateur client",
        _ => "Aucun rôle",
    };
}
