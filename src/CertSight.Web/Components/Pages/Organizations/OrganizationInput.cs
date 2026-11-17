using System.ComponentModel.DataAnnotations;
using CertSight.Core.Tenancy;

namespace CertSight.Web.Components.Pages.Organizations;

internal sealed class OrganizationInput
{
    [Required(ErrorMessage = "Le nom de l'organisation est obligatoire.")]
    [StringLength(Organization.NameMaxLength, ErrorMessage = "Le nom de l'organisation ne doit pas dépasser {1} caractères.")]
    public string Name { get; set; } = "";
}
