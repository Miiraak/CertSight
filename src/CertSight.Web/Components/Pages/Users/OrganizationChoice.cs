namespace CertSight.Web.Components.Pages.Users;

/// <summary>One checkbox of an organization list, posted as <c>Prefix[i].Id</c> and <c>Prefix[i].Selected</c>.</summary>
internal sealed class OrganizationChoice
{
    public Guid Id { get; set; }

    public bool Selected { get; set; }

    public static List<Guid> SelectedIds(IEnumerable<OrganizationChoice> choices) =>
        [.. choices.Where(c => c.Selected).Select(c => c.Id).Distinct()];
}
