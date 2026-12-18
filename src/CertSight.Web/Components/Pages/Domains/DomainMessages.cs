using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;

namespace CertSight.Web.Components.Pages.Domains;

internal static class DomainMessages
{
    public static string For(DomainOperationResult result) => result.Status switch
    {
        DomainOperationStatus.InvalidHostname => For(result.HostnameError),
        DomainOperationStatus.Duplicate => "Ce nom d'hôte est déjà surveillé sur ce port pour cette organisation.",
        DomainOperationStatus.OrganizationNotFound => "L'organisation sélectionnée est introuvable.",
        _ => "L'opération a échoué.",
    };

    public static string For(DomainImportError error) => error switch
    {
        DomainImportError.Empty => "Collez au moins une ligne à importer.",
        DomainImportError.LimitExceeded => $"L'import est limité à {DomainService.MaxImportRows} lignes et {DomainService.MaxImportLength} caractères.",
        _ => "Une organisation ou un domaine a changé pendant l'import. Vérifiez les lignes à nouveau.",
    };

    public static string For(DomainImportLine line) => line.Error switch
    {
        DomainImportLineError.Format => "Saisissez une ligne au format « hôte[:port];organisation ».",
        DomainImportLineError.Hostname => For(line.HostnameError),
        DomainImportLineError.Port => "Le port doit être compris entre 1 et 65535.",
        DomainImportLineError.OrganizationNotFound => "L'organisation est introuvable.",
        DomainImportLineError.AmbiguousOrganization => "Plusieurs organisations portent ce nom. Renommez-les pour pouvoir identifier la bonne.",
        DomainImportLineError.Duplicate => "Ce nom d'hôte et ce port sont déjà présents pour cette organisation.",
        _ => "Prête à importer",
    };

    private static string For(HostnameError? error) => error switch
    {
        HostnameError.Required => "Le nom d'hôte est obligatoire.",
        HostnameError.IpAddress => "Saisissez un nom d'hôte et non une adresse IP.",
        HostnameError.TooLong => $"Le nom d'hôte ne doit pas dépasser {HostnameValidator.MaxLength} caractères.",
        HostnameError.MissingDot => "Saisissez un nom complet avec son extension, par exemple « www.client.ch ».",
        HostnameError.PublicSuffix => "Ce nom est une extension publique (par exemple « co.uk ») : saisissez le domaine du client, par exemple « client.co.uk ».",
        _ => "Le nom d'hôte n'est pas valide : saisissez uniquement le nom (sans « https:// » ni chemin), avec des lettres, des chiffres et des tirets, 63 caractères au plus entre deux points.",
    };
}
