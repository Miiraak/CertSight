using System.Net;
using System.Text.RegularExpressions;
using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Tenancy;
using CertSight.Infrastructure.Tests;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CertSight.Web.Tests.Organizations;

[Trait("Category", "Integration")]
public sealed partial class OrganizationPagesTests
{
    private const string Password = TestUsers.Password;

    [Fact]
    public async Task AdminCanCreateListRenameAndDeleteOrganizations()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(client, "Contoso IT", "admin@contoso.ch", Password, cancellationToken)).Dispose();

        using var created = await CreateAsync(client, "  Client Alpha  ", cancellationToken);
        var id = Assert.Single(await ListIdsAsync(client, cancellationToken));
        var afterCreate = await GetPageAsync(client, "/organizations", cancellationToken);
        using var renamed = await RenameAsync(client, id, "Client Beta", cancellationToken);
        var afterRename = await GetPageAsync(client, "/organizations", cancellationToken);
        using var deleted = await DeleteAsync(client, id, cancellationToken);
        var afterDelete = await GetPageAsync(client, "/organizations", cancellationToken);

        Assert.Equal("/organizations", FormClient.RedirectPath(created));
        Assert.Contains($"href=\"organizations/{id}\">Client Alpha</a>", afterCreate, StringComparison.Ordinal);
        Assert.Equal("/organizations", FormClient.RedirectPath(renamed));
        Assert.Contains($"href=\"organizations/{id}\">Client Beta</a>", afterRename, StringComparison.Ordinal);
        Assert.DoesNotContain("Client Alpha", afterRename, StringComparison.Ordinal);
        Assert.Equal("/organizations", FormClient.RedirectPath(deleted));
        Assert.Contains("Aucune organisation", afterDelete, StringComparison.Ordinal);
        await using var context = database.CreateContext();
        Assert.Empty(await context.Organizations.IgnoreQueryFilters().ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task AdminCanCreateEditAndViewOrganizationProfile()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var admin = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(admin, "Contoso IT", "admin@contoso.ch", Password, cancellationToken)).Dispose();

        using var created = await FormClient.SubmitAsync(admin, "/organizations/new", "create-organization",
        [
            new("Input.Name", " Client Alpha "),
            new("Input.LegalName", "Alpha SA"),
            new("Input.RegistrationNumber", "CHE-123"),
            new("Input.ContactName", "Support Alpha"),
            new("Input.ContactEmail", "support@example.ch"),
            new("Input.ContactPhone", "+41 44 123 45 67"),
            new("Input.Website", "https://example.ch"),
            new("Input.AddressLine1", "Rue Centrale 1"),
            new("Input.AddressLine2", "Bâtiment B"),
            new("Input.PostalCode", "1000"),
            new("Input.City", "Lausanne"),
            new("Input.Country", "Suisse"),
            new("Input.Notes", "<script>unsafe</script>"),
        ], cancellationToken);
        var id = Assert.Single(await ListIdsAsync(admin, cancellationToken));
        var detail = await admin.GetStringAsync($"/organizations/{id}", cancellationToken);
        var edit = await GetPageAsync(admin, $"/organizations/{id}/edit", cancellationToken);
        using var updated = await FormClient.SubmitAsync(admin, $"/organizations/{id}/edit", "edit-organization",
        [
            new("Input.Name", "Client Alpha"),
            new("Input.LegalName", "Alpha Sàrl"),
            new("Input.ContactEmail", "new@example.ch"),
            new("Input.City", "Genève"),
        ], cancellationToken);
        var afterUpdate = await GetPageAsync(admin, $"/organizations/{id}", cancellationToken);

        Assert.Equal("/organizations", FormClient.RedirectPath(created));
        Assert.Contains("Alpha SA", detail, StringComparison.Ordinal);
        Assert.Contains("CHE-123", detail, StringComparison.Ordinal);
        Assert.Contains("support@example.ch", detail, StringComparison.Ordinal);
        Assert.Contains("Lausanne", detail, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;unsafe&lt;/script&gt;", detail, StringComparison.Ordinal);
        Assert.Contains("Alpha SA", edit, StringComparison.Ordinal);
        Assert.Equal("/organizations", FormClient.RedirectPath(updated));
        Assert.Contains("Alpha Sàrl", afterUpdate, StringComparison.Ordinal);
        Assert.Contains("new@example.ch", afterUpdate, StringComparison.Ordinal);
        Assert.Contains("Genève", afterUpdate, StringComparison.Ordinal);
        Assert.DoesNotContain("CHE-123", afterUpdate, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Input.ContactEmail", "not-an-email", "e-mail du contact n'est pas valide")]
    [InlineData("Input.Website", "javascript:alert(1)", "site web doit être une adresse HTTP")]
    public async Task InvalidProfileValuesAreRejected(string field, string value, string error)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var admin = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(admin, "Contoso IT", "admin@contoso.ch", Password, cancellationToken)).Dispose();

        using var response = await FormClient.SubmitAsync(admin, "/organizations/new", "create-organization",
            [new("Input.Name", "Client"), new(field, value)], cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(error, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        Assert.Empty(await ListIdsAsync(admin, cancellationToken));
    }

    [Fact]
    public async Task CreateRejectsBlankName()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(client, "Contoso IT", "admin@contoso.ch", Password, cancellationToken)).Dispose();

        using var response = await CreateAsync(client, "   ", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("nom de l'organisation est obligatoire", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        Assert.Empty(await ListIdsAsync(client, cancellationToken));
    }

    [Fact]
    public async Task OrganizationsOfAnotherMspAccountAreNotFound()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var adminOfA = factory.CreateHttpsClient();
        using var adminOfB = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(adminOfA, "Contoso IT", "admin@contoso.ch", Password, cancellationToken)).Dispose();
        (await FormClient.RegisterAsync(adminOfB, "Fabrikam", "admin@fabrikam.ch", Password, cancellationToken)).Dispose();
        (await CreateAsync(adminOfA, "Client A1", cancellationToken)).Dispose();
        var id = Assert.Single(await ListIdsAsync(adminOfA, cancellationToken));

        var listOfB = await GetPageAsync(adminOfB, "/organizations", cancellationToken);
        using var editPage = await adminOfB.GetAsync($"/organizations/{id}/edit", cancellationToken);
        using var detailPage = await adminOfB.GetAsync($"/organizations/{id}", cancellationToken);
        using var deletePage = await adminOfB.GetAsync($"/organizations/{id}/delete", cancellationToken);
        using var rename = await RenameAsync(adminOfB, id, "Hijacked", cancellationToken, tokenPath: "/organizations/new");
        using var notifications = await adminOfB.GetAsync($"/organizations/{id}/notifications", cancellationToken);
        using var notificationUpdate = await FormClient.SubmitAsync(adminOfB, $"/organizations/{id}/notifications",
            "save-notification-recipients", [new("Input.Recipients", "hijacked@example.ch")], cancellationToken, tokenPath: "/organizations/new");
        using var delete = await DeleteAsync(adminOfB, id, cancellationToken, tokenPath: "/organizations/new");

        Assert.DoesNotContain("Client A1", listOfB, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, editPage.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, detailPage.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, notifications.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deletePage.StatusCode);
        // Refused before any change: the page renders no form to submit to.
        Assert.InRange((int)rename.StatusCode, 400, 499);
        Assert.InRange((int)notificationUpdate.StatusCode, 400, 499);
        Assert.InRange((int)delete.StatusCode, 400, 499);
        await using var context = database.CreateContext();
        Assert.Equal("Client A1", (await context.Organizations.IgnoreQueryFilters().SingleAsync(cancellationToken)).Name);
    }

    [Fact]
    public async Task DeleteIsRefusedWhileOrganizationHasDomains()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(client, "Contoso IT", "admin@contoso.ch", Password, cancellationToken)).Dispose();
        (await CreateAsync(client, "Client A1", cancellationToken)).Dispose();
        var id = Assert.Single(await ListIdsAsync(client, cancellationToken));
        await using (var context = database.CreateContext())
        {
            var mspAccountId = (await context.MspAccounts.SingleAsync(cancellationToken)).Id;
            context.Add(new MonitoredDomain(mspAccountId, id, "www.client.ch", MonitoredDomain.DefaultPort, "client.ch"));
            await context.SaveChangesAsync(cancellationToken);
        }

        using var response = await DeleteAsync(client, id, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("encore des domaines surveillés", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        Assert.Equal([id], await ListIdsAsync(client, cancellationToken));
    }

    [Theory]
    [InlineData(Roles.MspOperator)]
    [InlineData(Roles.ClientUser)]
    public async Task OnlyMspAdminsCanManageOrganizations(string role)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var admin = factory.CreateHttpsClient();
        using var user = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(admin, "Contoso IT", "admin@contoso.ch", Password, cancellationToken)).Dispose();
        (await CreateAsync(admin, "Client A1", cancellationToken)).Dispose();
        var id = Assert.Single(await ListIdsAsync(admin, cancellationToken));
        var adminHome = await GetPageAsync(admin, "/", cancellationToken);
        await using (var context = database.CreateContext())
        {
            await TestUsers.CreateAsync(factory, (await context.MspAccounts.SingleAsync(cancellationToken)).Id, "user@contoso.ch", role);
        }

        (await FormClient.LoginAsync(user, "user@contoso.ch", Password, cancellationToken)).Dispose();

        var userHome = await GetPageAsync(user, "/", cancellationToken);
        string[] paths = ["/organizations", "/organizations/new", $"/organizations/{id}/edit", $"/organizations/{id}/notifications", $"/organizations/{id}/delete"];
        var redirects = new List<string?>();
        foreach (var path in paths)
        {
            using var response = await user.GetAsync(path, cancellationToken);
            redirects.Add(FormClient.RedirectPath(response));
        }

        Assert.Contains("href=\"organizations\"", adminHome, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"organizations\"", userHome, StringComparison.Ordinal);
        Assert.All(redirects, redirect => Assert.Equal("/Account/AccessDenied", redirect));
    }

    [Fact]
    public async Task AdminCanManageNotificationRecipientsAndInvalidInputIsNotSaved()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var admin = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(admin, "Contoso IT", "admin@contoso.ch", Password, cancellationToken)).Dispose();
        (await CreateAsync(admin, "Client A1", cancellationToken)).Dispose();
        var id = Assert.Single(await ListIdsAsync(admin, cancellationToken));
        var path = $"/organizations/{id}/notifications";

        using var saved = await FormClient.SubmitAsync(admin, path, "save-notification-recipients",
            [new("Input.Recipients", "support@example.ch\r\nother@example.ch\nsupport@example.ch")], cancellationToken);
        var page = await GetPageAsync(admin, path, cancellationToken);
        using var invalid = await FormClient.SubmitAsync(admin, path, "save-notification-recipients",
            [new("Input.Recipients", "invalid address")], cancellationToken);
        var error = WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync(cancellationToken));

        Assert.Equal("/organizations", FormClient.RedirectPath(saved));
        Assert.Contains("other@example.ch", page, StringComparison.Ordinal);
        Assert.Contains("support@example.ch", page, StringComparison.Ordinal);
        Assert.Contains("Vérifiez les adresses", error, StringComparison.Ordinal);
        await using var context = database.CreateContext();
        var accountId = (await context.MspAccounts.SingleAsync(cancellationToken)).Id;
        var tenant = new TenantContext(Options.Create(new IdentityOptions()));
        tenant.SetSystem(accountId);
        await using var tenantContext = database.CreateContext(tenant);
        Assert.Equal(["other@example.ch", "support@example.ch"],
            (await tenantContext.Organizations.SingleAsync(cancellationToken)).NotificationRecipients);
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, string name, CancellationToken cancellationToken) =>
        FormClient.SubmitAsync(client, "/organizations/new", "create-organization", [new("Input.Name", name)], cancellationToken);

    private static Task<HttpResponseMessage> RenameAsync(
        HttpClient client, Guid id, string name, CancellationToken cancellationToken, string? tokenPath = null) =>
        FormClient.SubmitAsync(client, $"/organizations/{id}/edit", "edit-organization", [new("Input.Name", name)], cancellationToken, tokenPath);

    private static Task<HttpResponseMessage> DeleteAsync(
        HttpClient client, Guid id, CancellationToken cancellationToken, string? tokenPath = null) =>
        FormClient.SubmitAsync(client, $"/organizations/{id}/delete", "delete-organization", [], cancellationToken, tokenPath);

    private static async Task<string> GetPageAsync(HttpClient client, string path, CancellationToken cancellationToken) =>
        WebUtility.HtmlDecode(await client.GetStringAsync(path, cancellationToken));

    private static async Task<List<Guid>> ListIdsAsync(HttpClient client, CancellationToken cancellationToken) =>
        [.. EditLinkRegex().Matches(await GetPageAsync(client, "/organizations", cancellationToken)).Select(m => Guid.Parse(m.Groups[1].Value))];

    [GeneratedRegex("""href="organizations/([0-9a-f-]{36})/edit"[^>]*>""")]
    private static partial Regex EditLinkRegex();
}
