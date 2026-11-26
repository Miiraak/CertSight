using System.ComponentModel.DataAnnotations;
using CertSight.Core.Tenancy;

namespace CertSight.Web.Components.Pages.Organizations;

public sealed class OrganizationInput : IValidatableObject
{
    [Required(ErrorMessage = "Le nom de l'organisation est obligatoire.")]
    [StringLength(Organization.NameMaxLength, ErrorMessage = "Le nom de l'organisation ne doit pas dépasser {1} caractères.")]
    public string Name { get; set; } = "";

    [StringLength(Organization.DetailMaxLength, ErrorMessage = "La raison sociale est trop longue.")]
    public string? LegalName { get; set; }

    [StringLength(Organization.DetailMaxLength, ErrorMessage = "Le numéro d'identification est trop long.")]
    public string? RegistrationNumber { get; set; }

    [StringLength(Organization.DetailMaxLength, ErrorMessage = "Le nom du contact est trop long.")]
    public string? ContactName { get; set; }

    [StringLength(EmailAddressValidator.MaxLength, ErrorMessage = "L'adresse e-mail est trop longue.")]
    public string? ContactEmail { get; set; }

    [StringLength(Organization.DetailMaxLength, ErrorMessage = "Le numéro de téléphone est trop long.")]
    public string? ContactPhone { get; set; }

    [StringLength(Organization.WebsiteMaxLength, ErrorMessage = "L'adresse du site web est trop longue.")]
    public string? Website { get; set; }

    [StringLength(Organization.DetailMaxLength, ErrorMessage = "L'adresse est trop longue.")]
    public string? AddressLine1 { get; set; }

    [StringLength(Organization.DetailMaxLength, ErrorMessage = "Le complément d'adresse est trop long.")]
    public string? AddressLine2 { get; set; }

    [StringLength(Organization.DetailMaxLength, ErrorMessage = "Le code postal est trop long.")]
    public string? PostalCode { get; set; }

    [StringLength(Organization.DetailMaxLength, ErrorMessage = "La ville est trop longue.")]
    public string? City { get; set; }

    [StringLength(Organization.DetailMaxLength, ErrorMessage = "Le pays est trop long.")]
    public string? Country { get; set; }

    [StringLength(Organization.NotesMaxLength, ErrorMessage = "Les notes sont trop longues.")]
    public string? Notes { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(ContactEmail) && !EmailAddressValidator.IsValid(ContactEmail.Trim()))
        {
            yield return new ValidationResult("L'adresse e-mail du contact n'est pas valide.", [nameof(ContactEmail)]);
        }

        if (!string.IsNullOrWhiteSpace(Website) && !Organization.IsValidWebsite(Website.Trim()))
        {
            yield return new ValidationResult("Le site web doit être une adresse HTTP ou HTTPS sans identifiants.", [nameof(Website)]);
        }
    }

    public OrganizationProfile ToProfile() => new()
    {
        LegalName = LegalName,
        RegistrationNumber = RegistrationNumber,
        ContactName = ContactName,
        ContactEmail = ContactEmail,
        ContactPhone = ContactPhone,
        Website = Website,
        AddressLine1 = AddressLine1,
        AddressLine2 = AddressLine2,
        PostalCode = PostalCode,
        City = City,
        Country = Country,
        Notes = Notes,
    };

    public static OrganizationInput FromOrganization(Organization organization) => new()
    {
        Name = organization.Name,
        LegalName = organization.LegalName,
        RegistrationNumber = organization.RegistrationNumber,
        ContactName = organization.ContactName,
        ContactEmail = organization.ContactEmail,
        ContactPhone = organization.ContactPhone,
        Website = organization.Website,
        AddressLine1 = organization.AddressLine1,
        AddressLine2 = organization.AddressLine2,
        PostalCode = organization.PostalCode,
        City = organization.City,
        Country = organization.Country,
        Notes = organization.Notes,
    };
}
