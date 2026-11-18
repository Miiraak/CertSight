using System.ComponentModel.DataAnnotations;
using CertSight.Core.Monitoring;

namespace CertSight.Web.Components.Pages.Domains;

public class DomainInput
{
    [Required(ErrorMessage = "Le nom d'hôte est obligatoire.")]
    [StringLength(HostnameValidator.MaxLength, ErrorMessage = "Le nom d'hôte ne doit pas dépasser {1} caractères.")]
    public string Hostname { get; set; } = "";

    [Range(1, 65535, ErrorMessage = "Le port doit être compris entre {1} et {2}.")]
    public int Port { get; set; } = MonitoredDomain.DefaultPort;
}
