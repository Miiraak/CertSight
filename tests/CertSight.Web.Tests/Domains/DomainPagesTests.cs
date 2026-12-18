using System.Net;
using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Tenancy;
using CertSight.Infrastructure.Tests;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CertSight.Web.Tests.Domains;

[Trait("Category", "Integration")]
public sealed class DomainPagesTests
{
    [Fact]
    public async Task OperatorAddsEditsAndDeletesNormalizedDomain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var organizationId = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var operatorClient = await scenario.SignInAsync("operator@contoso.ch", Roles.MspOperator, cancellationToken);

        var createPage = await GetPageAsync(operatorClient, "/domains/new", cancellationToken);
        using var created = await CreateAsync(operatorClient, organizationId, "  WWW.Bücher.CH. ", "443", cancellationToken);
        var domain = Assert.Single(await scenario.DomainsAsync(cancellationToken));
        var listAfterCreate = await GetPageAsync(operatorClient, "/domains", cancellationToken);
        // Without the checkbox field, monitoring is suspended.
        using var edited = await FormClient.SubmitAsync(operatorClient, $"/domains/{domain.Id}/edit", "edit-domain",
        [
            new("Input.Hostname", "API.Client.co.uk"),
            new("Input.Port", "8443"),
        ], cancellationToken);
        var editedDomain = Assert.Single(await scenario.DomainsAsync(cancellationToken));
        var listAfterEdit = await GetPageAsync(operatorClient, "/domains", cancellationToken);
        using var deleted = await FormClient.SubmitAsync(operatorClient, $"/domains/{domain.Id}/delete", "delete-domain", [], cancellationToken);

        Assert.Matches("id=\"Input.Port\"[^>]*value=\"443\"", createPage);
        Assert.Equal("/domains", FormClient.RedirectPath(created));
        Assert.Equal(
            (organizationId, "www.xn--bcher-kva.ch", 443, "xn--bcher-kva.ch", true),
            (domain.OrganizationId, domain.Hostname, domain.Port, domain.RegistrableDomain, domain.IsEnabled));
        Assert.Contains("www.xn--bcher-kva.ch", listAfterCreate, StringComparison.Ordinal);
        Assert.Contains("(www.bücher.ch)", listAfterCreate, StringComparison.Ordinal);
        Assert.Contains("Active", listAfterCreate, StringComparison.Ordinal);
        Assert.Equal("/domains", FormClient.RedirectPath(edited));
        Assert.Equal(
            (domain.Id, "api.client.co.uk", 8443, "client.co.uk", false),
            (editedDomain.Id, editedDomain.Hostname, editedDomain.Port, editedDomain.RegistrableDomain, editedDomain.IsEnabled));
        Assert.Contains("Suspendue", listAfterEdit, StringComparison.Ordinal);
        Assert.Equal("/domains", FormClient.RedirectPath(deleted));
        Assert.Empty(await scenario.DomainsAsync(cancellationToken));
    }

    [Fact]
    public async Task DomainListSearchPaginatesAndRespectsTenantFilters()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var a1 = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var a2 = await scenario.AddOrganizationAsync("Client A2", cancellationToken);
        await scenario.AddDomainsAsync(
            a1, Enumerable.Range(0, 27).Select(index => $"site-{index:D2}.client-a1.ch"), cancellationToken);
        await scenario.AddDomainsAsync(a2, ["site-26.client-a2.ch"], cancellationToken);
        var firstPage = await GetPageAsync(scenario.Admin, "/domains?page=1", cancellationToken);
        var lastPage = await GetPageAsync(scenario.Admin, "/domains?page=999", cancellationToken);
        var filtered = await GetPageAsync(scenario.Admin, $"/domains?organizationId={a1}&search=site-26", cancellationToken);
        var client = await scenario.SignInAsync("client@a1.ch", Roles.ClientUser, cancellationToken, memberOf: a1);
        var clientSearch = await GetPageAsync(client, "/domains?search=site-26", cancellationToken);

        Assert.Contains("Affichage 1–25 sur 28 domaines", firstPage, StringComparison.Ordinal);
        Assert.Contains("site-00.client-a1.ch", firstPage, StringComparison.Ordinal);
        Assert.DoesNotContain("site-25.client-a1.ch", firstPage, StringComparison.Ordinal);
        Assert.Contains("site-25.client-a1.ch", lastPage, StringComparison.Ordinal);
        Assert.Contains("site-26.client-a1.ch", lastPage, StringComparison.Ordinal);
        Assert.Contains("2 / 2", lastPage, StringComparison.Ordinal);
        Assert.Contains("site-26.client-a1.ch", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("site-26.client-a2.ch", filtered, StringComparison.Ordinal);
        Assert.Contains("site-26.client-a1.ch", clientSearch, StringComparison.Ordinal);
        Assert.DoesNotContain("site-26.client-a2.ch", clientSearch, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("co.uk", "443", "Ce nom est une extension publique")]
    [InlineData("192.0.2.1", "443", "Saisissez un nom d'hôte et non une adresse IP.")]
    [InlineData("localhost", "443", "Saisissez un nom complet avec son extension")]
    [InlineData("https://www.client.ch/", "443", "Le nom d'hôte n'est pas valide")]
    [InlineData("www.client.ch", "0", "Le port doit être compris entre 1 et 65535.")]
    public async Task InvalidDomainIsRefusedWithExplicitMessage(string hostname, string port, string message)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var organizationId = await scenario.AddOrganizationAsync("Client A1", cancellationToken);

        using var response = await CreateAsync(scenario.Admin, organizationId, hostname, port, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(message, await ReadAsync(response, cancellationToken), StringComparison.Ordinal);
        Assert.Empty(await scenario.DomainsAsync(cancellationToken));
    }

    [Fact]
    public async Task SameHostnameAndPortIsRefusedOnlyWithinOneOrganization()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var a1 = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var a2 = await scenario.AddOrganizationAsync("Client A2", cancellationToken);

        using var first = await CreateAsync(scenario.Admin, a1, "www.client.ch", "443", cancellationToken);
        using var duplicate = await CreateAsync(scenario.Admin, a1, "WWW.CLIENT.CH.", "443", cancellationToken);
        using var otherPort = await CreateAsync(scenario.Admin, a1, "www.client.ch", "8443", cancellationToken);
        using var otherOrganization = await CreateAsync(scenario.Admin, a2, "www.client.ch", "443", cancellationToken);
        var otherPortId = (await scenario.DomainsAsync(cancellationToken)).Single(d => d.Port == 8443).Id;
        using var editToDuplicate = await FormClient.SubmitAsync(scenario.Admin, $"/domains/{otherPortId}/edit", "edit-domain",
        [
            new("Input.Hostname", "www.client.ch"),
            new("Input.Port", "443"),
            new("Input.IsEnabled", "true"),
        ], cancellationToken);

        const string Message = "Ce nom d'hôte est déjà surveillé sur ce port pour cette organisation.";
        Assert.Equal("/domains", FormClient.RedirectPath(first));
        Assert.Contains(Message, await ReadAsync(duplicate, cancellationToken), StringComparison.Ordinal);
        Assert.Equal("/domains", FormClient.RedirectPath(otherPort));
        Assert.Equal("/domains", FormClient.RedirectPath(otherOrganization));
        Assert.Contains(Message, await ReadAsync(editToDuplicate, cancellationToken), StringComparison.Ordinal);
        Assert.Equal(3, (await scenario.DomainsAsync(cancellationToken)).Count);
        Assert.Equal(8443, (await scenario.DomainsAsync(cancellationToken)).Single(d => d.Id == otherPortId).Port);
    }

    [Fact]
    public async Task ClientUserOnlyViewsDomainsOfOwnOrganizations()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var a1 = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var a2 = await scenario.AddOrganizationAsync("Client A2", cancellationToken);
        var domainOfA1 = await scenario.AddDomainAsync(a1, "www.client-a1.ch", cancellationToken);
        await scenario.AddDomainAsync(a2, "www.client-a2.ch", cancellationToken);
        var client = await scenario.SignInAsync("client@contoso.ch", Roles.ClientUser, cancellationToken, memberOf: a1);

        var list = await GetPageAsync(client, "/domains", cancellationToken);
        var redirects = new List<string?>();
        foreach (var path in (string[])["/domains/new", $"/domains/{domainOfA1}/edit", $"/domains/{domainOfA1}/delete"])
        {
            using var response = await client.GetAsync(path, cancellationToken);
            redirects.Add(FormClient.RedirectPath(response));
        }

        Assert.Contains("www.client-a1.ch", list, StringComparison.Ordinal);
        Assert.DoesNotContain("www.client-a2.ch", list, StringComparison.Ordinal);
        Assert.DoesNotContain("Nouveau domaine", list, StringComparison.Ordinal);
        Assert.DoesNotContain("Modifier", list, StringComparison.Ordinal);
        Assert.All(redirects, redirect => Assert.Equal("/Account/AccessDenied", redirect));
    }

    [Fact]
    public async Task DashboardDomainsAndAlertsCanBeFilteredWithoutExposingOtherOrganizations()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var a1 = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var a2 = await scenario.AddOrganizationAsync("Client A2", cancellationToken);
        var domainA1 = await scenario.AddDomainAsync(a1, "www.client-a1.ch", cancellationToken);
        var domainA2 = await scenario.AddDomainAsync(a2, "www.client-a2.ch", cancellationToken);
        await scenario.AddSnapshotsAsync(domainA1, DateTimeOffset.UtcNow.AddDays(5), cancellationToken);
        await scenario.AddSnapshotsAsync(domainA2, DateTimeOffset.UtcNow.AddDays(6), cancellationToken);
        await scenario.AddAlertAsync(domainA1, "Alerte A1", cancellationToken);
        await scenario.AddAlertAsync(domainA2, "Alerte A2", cancellationToken);
        var client = await scenario.SignInAsync("client@a1.ch", Roles.ClientUser, cancellationToken, memberOf: a1);
        using var otherMsp = scenario.Factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(otherMsp, "Other MSP", "admin@other.ch", TestUsers.Password, cancellationToken)).Dispose();

        var global = await GetPageAsync(scenario.Admin, "/", cancellationToken);
        var dashboard = await GetPageAsync(scenario.Admin, $"/?organizationId={a1}", cancellationToken);
        var domains = await GetPageAsync(scenario.Admin, $"/domains?organizationId={a1}", cancellationToken);
        var alerts = await GetPageAsync(scenario.Admin, $"/alerts?organizationId={a1}", cancellationToken);
        using var clientDetail = await client.GetAsync($"/organizations/{a1}", cancellationToken);
        using var hiddenDetail = await client.GetAsync($"/organizations/{a2}", cancellationToken);

        Assert.Contains("www.client-a1.ch", global, StringComparison.Ordinal);
        Assert.Contains("www.client-a2.ch", global, StringComparison.Ordinal);
        Assert.Contains("www.client-a1.ch", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("www.client-a2.ch", dashboard, StringComparison.Ordinal);
        Assert.Matches("""<div class="stat-value">1</div>\s*<div class="stat-label">Domaines</div>""", dashboard);
        Assert.Contains($"domains?organizationId={a1}", dashboard, StringComparison.Ordinal);
        Assert.Contains("www.client-a1.ch", domains, StringComparison.Ordinal);
        Assert.DoesNotContain("www.client-a2.ch", domains, StringComparison.Ordinal);
        Assert.Contains("Alerte A1", alerts, StringComparison.Ordinal);
        Assert.DoesNotContain("Alerte A2", alerts, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, clientDetail.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hiddenDetail.StatusCode);

        foreach (var path in (string[])[$"/?organizationId={a2}", $"/domains?organizationId={a2}", $"/alerts?organizationId={a2}"])
        {
            using var response = await client.GetAsync(path, cancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        using var otherDashboard = await otherMsp.GetAsync($"/?organizationId={a1}", cancellationToken);
        using var otherOrganization = await otherMsp.GetAsync($"/organizations/{a1}", cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, otherDashboard.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, otherOrganization.StatusCode);
    }

    [Fact]
    public async Task CheckingAFilteredOrganizationDoesNotCheckOtherOrganizations()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken, services =>
        {
            services.AddSingleton<ISslCertificateChecker, FakeSslChecker>();
            services.AddSingleton<IDnsChecker, FakeDnsChecker>();
            services.AddSingleton<IDomainRegistrationChecker, FakeRegistrationChecker>();
        });
        var a1 = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var a2 = await scenario.AddOrganizationAsync("Client A2", cancellationToken);
        var domainA1 = await scenario.AddDomainAsync(a1, "www.client-a1.ch", cancellationToken);
        await scenario.AddDomainAsync(a2, "www.client-a2.ch", cancellationToken);

        using var response = await FormClient.SubmitAsync(
            scenario.Admin, $"/domains?organizationId={a1}", "check-all", [], cancellationToken);

        Assert.Equal("/domains", FormClient.RedirectPath(response));
        Assert.Contains($"organizationId={a1}", response.Headers.Location?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, await scenario.SnapshotCountAsync(cancellationToken));
        await using var context = scenario.Database.CreateContext(SystemTenant(scenario.AccountId));
        Assert.Equal(domainA1, (await context.SslCertificateSnapshots.SingleAsync(cancellationToken)).MonitoredDomainId);
    }

    [Fact]
    public async Task DomainsAndOrganizationsOfAnotherMspAccountAreNotFound()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var organizationOfA = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var domainOfA = await scenario.AddDomainAsync(organizationOfA, "www.client-a1.ch", cancellationToken);
        using var adminOfB = scenario.Factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(adminOfB, "Fabrikam", "admin@fabrikam.ch", TestUsers.Password, cancellationToken)).Dispose();
        await using (var context = scenario.Database.CreateContext())
        {
            var accountOfB = (await context.MspAccounts.SingleAsync(a => a.Name == "Fabrikam", cancellationToken)).Id;
            context.Organizations.Add(new Organization(accountOfB, "Client B1"));
            await context.SaveChangesAsync(cancellationToken);
        }

        var listOfB = await GetPageAsync(adminOfB, "/domains", cancellationToken);
        using var editPage = await adminOfB.GetAsync($"/domains/{domainOfA}/edit", cancellationToken);
        using var deletePage = await adminOfB.GetAsync($"/domains/{domainOfA}/delete", cancellationToken);
        using var edit = await FormClient.SubmitAsync(adminOfB, $"/domains/{domainOfA}/edit", "edit-domain",
            [new("Input.Hostname", "www.hijacked.ch"), new("Input.Port", "443")], cancellationToken, tokenPath: "/domains/new");
        using var delete = await FormClient.SubmitAsync(adminOfB, $"/domains/{domainOfA}/delete", "delete-domain", [], cancellationToken, tokenPath: "/domains/new");
        using var create = await CreateAsync(adminOfB, organizationOfA, "www.hijacked.ch", "443", cancellationToken);

        Assert.DoesNotContain("www.client-a1.ch", listOfB, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, editPage.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deletePage.StatusCode);
        Assert.InRange((int)edit.StatusCode, 400, 499);
        Assert.InRange((int)delete.StatusCode, 400, 499);
        Assert.Contains("L'organisation sélectionnée est introuvable.", await ReadAsync(create, cancellationToken), StringComparison.Ordinal);
        var domain = Assert.Single(await scenario.DomainsAsync(cancellationToken));
        Assert.Equal((domainOfA, "www.client-a1.ch"), (domain.Id, domain.Hostname));
    }

    [Fact]
    public async Task DashboardAndDetailShowResultsOfVisibleDomainsOnly()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var a1 = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var a2 = await scenario.AddOrganizationAsync("Client A2", cancellationToken);
        var domainA1 = await scenario.AddDomainAsync(a1, "www.client-a1.ch", cancellationToken);
        var domainA2 = await scenario.AddDomainAsync(a2, "www.client-a2.ch", cancellationToken);
        await scenario.AddSnapshotsAsync(domainA1, DateTimeOffset.UtcNow.AddDays(5), cancellationToken);
        await scenario.AddSnapshotsAsync(domainA2, DateTimeOffset.UtcNow.AddDays(90), cancellationToken);
        var client = await scenario.SignInAsync("client@a1.ch", Roles.ClientUser, cancellationToken, memberOf: a1);

        var adminDashboard = await GetPageAsync(scenario.Admin, "/", cancellationToken);
        var clientDashboard = await GetPageAsync(client, "/", cancellationToken);
        var adminDetail = await GetPageAsync(scenario.Admin, $"/domains/{domainA1}", cancellationToken);
        var clientDetail = await GetPageAsync(client, $"/domains/{domainA1}", cancellationToken);
        using var hiddenDetail = await client.GetAsync($"/domains/{domainA2}", cancellationToken);
        var list = await GetPageAsync(scenario.Admin, "/domains", cancellationToken);

        Assert.Contains("Expire sous 7 j", adminDashboard, StringComparison.Ordinal);
        Assert.Contains("+ A 192.0.2.2", adminDetail, StringComparison.Ordinal);
        Assert.Contains("CN=www.client-a1.ch", adminDetail, StringComparison.Ordinal);
        Assert.Contains("Tout vérifier", adminDetail, StringComparison.Ordinal);
        Assert.Contains("Expire sous 7 j", clientDashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("client-a2", clientDashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("Tout vérifier", clientDetail, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, hiddenDetail.StatusCode);
        Assert.Contains("Valide", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OperatorChecksDomainNowAndClientUserCannot()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken, services =>
        {
            services.AddSingleton<ISslCertificateChecker, FakeSslChecker>();
            services.AddSingleton<IDnsChecker, FakeDnsChecker>();
            services.AddSingleton<IDomainRegistrationChecker, FakeRegistrationChecker>();
        });
        var organizationId = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var domainId = await scenario.AddDomainAsync(organizationId, "www.client-a1.ch", cancellationToken);
        var client = await scenario.SignInAsync("client@a1.ch", Roles.ClientUser, cancellationToken, memberOf: organizationId);

        using var denied = await FormClient.SubmitAsync(client, $"/domains/{domainId}", "check-domain", [], cancellationToken, tokenPath: "/");
        var deniedCount = await scenario.SnapshotCountAsync(cancellationToken);
        using var checkedNow = await FormClient.SubmitAsync(scenario.Admin, $"/domains/{domainId}", "check-domain", [], cancellationToken);
        var detail = await GetPageAsync(scenario.Admin, $"/domains/{domainId}", cancellationToken);

        Assert.Equal(0, deniedCount);
        Assert.Equal($"/domains/{domainId}", FormClient.RedirectPath(checkedNow));
        Assert.Equal(3, await scenario.SnapshotCountAsync(cancellationToken));
        Assert.Contains("Registrar SA", detail, StringComparison.Ordinal);
        Assert.Contains("CN=fake", detail, StringComparison.Ordinal);
        Assert.Contains("A 192.0.2.1", detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OperatorChecksOnlyOneKindAndThenEveryDomainAtOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken, services =>
        {
            services.AddSingleton<ISslCertificateChecker, FakeSslChecker>();
            services.AddSingleton<IDnsChecker, FakeDnsChecker>();
            services.AddSingleton<IDomainRegistrationChecker, FakeRegistrationChecker>();
        });
        var organizationId = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var domainId = await scenario.AddDomainAsync(organizationId, "www.client-a1.ch", cancellationToken);

        using var dns = await FormClient.SubmitAsync(scenario.Admin, $"/domains/{domainId}", "check-dns", [], cancellationToken);
        var afterDns = await scenario.SnapshotCountAsync(cancellationToken);
        using var all = await FormClient.SubmitAsync(scenario.Admin, "/domains", "check-all", [], cancellationToken);
        var list = await GetPageAsync(scenario.Admin, "/domains?checked=1&queued=0", cancellationToken);

        Assert.Equal(1, afterDns);
        Assert.Equal("/domains", FormClient.RedirectPath(all));
        Assert.Equal(4, await scenario.SnapshotCountAsync(cancellationToken));
        Assert.Equal(0, await scenario.PendingChecksAsync(cancellationToken));
        Assert.Contains("1 domaine(s) vérifié(s)", list, StringComparison.Ordinal);
        Assert.Contains("Surveillance automatique inactive", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ManualDomainCheckHonorsDisabledMonitoringTypes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken, services =>
        {
            services.AddSingleton<ISslCertificateChecker, FakeSslChecker>();
            services.AddSingleton<IDnsChecker, FakeDnsChecker>();
            services.AddSingleton<IDomainRegistrationChecker, FakeRegistrationChecker>();
        });
        var organizationId = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var domainId = await scenario.AddDomainAsync(organizationId, "www.client-a1.ch", cancellationToken);
        await using (var context = scenario.Database.CreateContext(SystemTenant(scenario.AccountId)))
        {
            var settings = new MonitoringSettings(scenario.AccountId);
            settings.Change(60, sslEnabled: false, dnsEnabled: true, registrationEnabled: false);
            context.MonitoringSettings.Add(settings);
            await context.SaveChangesAsync(cancellationToken);
        }

        var page = await GetPageAsync(scenario.Admin, $"/domains/{domainId}", cancellationToken);
        using var result = await FormClient.SubmitAsync(scenario.Admin, $"/domains/{domainId}", "check-domain", [], cancellationToken);

        Assert.DoesNotContain("Vérifier le SSL/TLS", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Vérifier le nom de domaine", page, StringComparison.Ordinal);
        Assert.Contains("Vérifier le DNS", page, StringComparison.Ordinal);
        Assert.Equal($"/domains/{domainId}", FormClient.RedirectPath(result));
        await using var check = scenario.Database.CreateContext(SystemTenant(scenario.AccountId));
        Assert.Empty(await check.SslCertificateSnapshots.ToListAsync(cancellationToken));
        Assert.Single(await check.DnsRecordSnapshots.ToListAsync(cancellationToken));
        Assert.Empty(await check.DomainRegistrationSnapshots.ToListAsync(cancellationToken));
        var storedSettings = await check.MonitoringSettings.SingleAsync(cancellationToken);
        storedSettings.Change(60, sslEnabled: false, dnsEnabled: false, registrationEnabled: false);
        await check.SaveChangesAsync(cancellationToken);

        var noChecks = await GetPageAsync(scenario.Admin, $"/domains/{domainId}", cancellationToken);
        Assert.Contains("Tous les types de contrôle sont désactivés", noChecks, StringComparison.Ordinal);
        Assert.DoesNotContain("Tout vérifier</button>", noChecks, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyAdministratorsSeeAndSaveSettings()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var operatorClient = await scenario.SignInAsync("operator@contoso.ch", Roles.MspOperator, cancellationToken);

        var page = await GetPageAsync(scenario.Admin, "/settings", cancellationToken);
        using var invalid = await FormClient.SubmitAsync(scenario.Admin, "/settings", "save-settings",
            [new("Input.CheckIntervalMinutes", "5"), new("Input.SslEnabled", "true")], cancellationToken);
        using var saved = await FormClient.SubmitAsync(scenario.Admin, "/settings", "save-settings",
            [new("Input.CheckIntervalMinutes", "60"), new("Input.SslEnabled", "true"), new("Input.RegistrationEnabled", "true")], cancellationToken);
        await using var context = scenario.Database.CreateContext();
        var settings = await context.MonitoringSettings.IgnoreQueryFilters().SingleAsync(cancellationToken);
        using var forbidden = await operatorClient.GetAsync("/settings", cancellationToken);

        Assert.Contains("value=\"360\"", page, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("L'intervalle doit être compris entre", await ReadAsync(invalid, cancellationToken), StringComparison.Ordinal);
        Assert.Equal("/settings", FormClient.RedirectPath(saved));
        Assert.Equal((60, true, false, true), (settings.CheckIntervalMinutes, settings.SslEnabled, settings.DnsEnabled, settings.RegistrationEnabled));
        Assert.NotEqual(HttpStatusCode.OK, forbidden.StatusCode);
    }

    [Fact]
    public async Task AdminCanDisableAndReenableNotificationAndRetentionFeatures()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);

        using var disabled = await FormClient.SubmitAsync(scenario.Admin, "/settings", "save-features",
        [
            new("FeaturesInput.RetentionMode", "Disabled"),
            new("FeaturesInput.RetentionDays", "90"),
        ], cancellationToken);
        await using (var context = scenario.Database.CreateContext(SystemTenant(scenario.AccountId)))
        {
            var settings = await context.MonitoringSettings.SingleAsync(cancellationToken);
            Assert.False(settings.NotificationsEnabledOverride);
            Assert.Equal(TimeSpan.Zero, settings.RetentionPeriodOverride);
        }
        using var enabled = await FormClient.SubmitAsync(scenario.Admin, "/settings", "save-features",
        [
            new("FeaturesInput.NotificationsEnabled", "true"),
            new("FeaturesInput.RetentionMode", "Enabled"),
            new("FeaturesInput.RetentionDays", "30"),
        ], cancellationToken);
        await using var check = scenario.Database.CreateContext(SystemTenant(scenario.AccountId));
        var reenabled = await check.MonitoringSettings.SingleAsync(cancellationToken);
        Assert.Equal("/settings", FormClient.RedirectPath(disabled));
        Assert.Equal("/settings", FormClient.RedirectPath(enabled));
        Assert.True(reenabled.NotificationsEnabledOverride);
        Assert.Equal(TimeSpan.FromDays(30), reenabled.RetentionPeriodOverride);
    }

    [Fact]
    public async Task AlertsArePerOrganizationAndOnlyOperatorsHandleThem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var a1 = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var a2 = await scenario.AddOrganizationAsync("Client A2", cancellationToken);
        var domain1 = await scenario.AddDomainAsync(a1, "www.client-a1.ch", cancellationToken);
        var domain2 = await scenario.AddDomainAsync(a2, "www.client-a2.ch", cancellationToken);
        var alert1 = await scenario.AddAlertAsync(domain1, "Le certificat expire dans 5 jour(s)", cancellationToken);
        await scenario.AddAlertAsync(domain2, "Le certificat expire dans 6 jour(s)", cancellationToken);
        var client = await scenario.SignInAsync("client@a1.ch", Roles.ClientUser, cancellationToken, memberOf: a1);

        var adminPage = await GetPageAsync(scenario.Admin, "/alerts", cancellationToken);
        var clientPage = await GetPageAsync(client, "/alerts", cancellationToken);
        var dashboard = await GetPageAsync(scenario.Admin, "/", cancellationToken);
        using var denied = await FormClient.SubmitAsync(client, "/alerts", $"resolve-{alert1}", [], cancellationToken, tokenPath: "/");
        var stateAfterDenied = await scenario.AlertStateAsync(alert1, cancellationToken);
        using var acknowledged = await FormClient.SubmitAsync(scenario.Admin, "/alerts", $"ack-{alert1}", [], cancellationToken);
        var stateAfterAck = await scenario.AlertStateAsync(alert1, cancellationToken);
        using var resolved = await FormClient.SubmitAsync(scenario.Admin, "/alerts", $"resolve-{alert1}", [], cancellationToken);

        Assert.Contains("client-a1", adminPage, StringComparison.Ordinal);
        Assert.Contains("client-a2", adminPage, StringComparison.Ordinal);
        Assert.Contains("client-a1", clientPage, StringComparison.Ordinal);
        Assert.DoesNotContain("client-a2", clientPage, StringComparison.Ordinal);
        Assert.DoesNotContain("Prendre en charge", clientPage, StringComparison.Ordinal);
        Assert.Contains("Alertes ouvertes", dashboard, StringComparison.Ordinal);
        Assert.Equal(AlertState.Open, stateAfterDenied);
        Assert.Equal(AlertState.Acknowledged, stateAfterAck);
        Assert.Equal(AlertState.Resolved, await scenario.AlertStateAsync(alert1, cancellationToken));
    }

    private sealed class FakeSslChecker : ISslCertificateChecker
    {
        public Task<SslCheckResult> CheckAsync(string hostname, int port, CancellationToken cancellationToken)
        {
            var notAfter = DateTimeOffset.UtcNow.AddDays(90);
            return Task.FromResult(new SslCheckResult(true, null, "CN=fake", "CN=issuer", notAfter.AddDays(-30), notAfter, "AB", [hostname], true, null, true));
        }
    }

    private sealed class FakeRegistrationChecker : IDomainRegistrationChecker
    {
        public Task<DomainRegistrationResult> CheckAsync(string registrableDomain, CancellationToken cancellationToken) =>
            Task.FromResult(new DomainRegistrationResult(true, null, "Registrar SA", null, DateTimeOffset.UtcNow.AddDays(200), []));
    }

    private sealed class FakeDnsChecker : IDnsChecker
    {
        public Task<DnsCheckResult> CheckAsync(string hostname, CancellationToken cancellationToken) =>
            Task.FromResult(new DnsCheckResult(true, null, [new("A", "192.0.2.1")]));
    }

    private static Task<HttpResponseMessage> CreateAsync(
        HttpClient client, Guid organizationId, string hostname, string port, CancellationToken cancellationToken) =>
        FormClient.SubmitAsync(client, "/domains/new", "create-domain",
        [
            new("Input.OrganizationId", organizationId.ToString()),
            new("Input.Hostname", hostname),
            new("Input.Port", port),
        ], cancellationToken);

    private static async Task<string> GetPageAsync(HttpClient client, string path, CancellationToken cancellationToken) =>
        WebUtility.HtmlDecode(await client.GetStringAsync(path, cancellationToken));

    private static async Task<string> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken));

    private static TenantContext SystemTenant(Guid accountId)
    {
        var tenant = new TenantContext(Options.Create(new IdentityOptions()));
        tenant.SetSystem(accountId);
        return tenant;
    }

    /// <summary>MSP account "Contoso IT" and its signed-in administrator.</summary>
    private sealed class Scenario : IAsyncDisposable
    {
        private readonly List<HttpClient> _clients = [];

        private Scenario(TestDatabase database, CertSightWebApplicationFactory factory)
        {
            Database = database;
            Factory = factory;
            Admin = factory.CreateHttpsClient();
            _clients.Add(Admin);
        }

        public TestDatabase Database { get; }

        public CertSightWebApplicationFactory Factory { get; }

        public HttpClient Admin { get; }

        public Guid AccountId { get; private set; }

        public static async Task<Scenario> CreateAsync(CancellationToken cancellationToken, Action<IServiceCollection>? configureServices = null)
        {
            var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
            var scenario = new Scenario(database, new CertSightWebApplicationFactory(database.ConnectionString, configureTestServices: configureServices));
            (await FormClient.RegisterAsync(scenario.Admin, "Contoso IT", "admin@contoso.ch", TestUsers.Password, cancellationToken)).Dispose();
            await using var context = database.CreateContext();
            scenario.AccountId = (await context.MspAccounts.SingleAsync(cancellationToken)).Id;
            return scenario;
        }

        public async Task<Guid> AddOrganizationAsync(string name, CancellationToken cancellationToken)
        {
            var organization = new Organization(AccountId, name);
            await using var context = Database.CreateContext();
            context.Organizations.Add(organization);
            await context.SaveChangesAsync(cancellationToken);
            return organization.Id;
        }

        public async Task<Guid> AddDomainAsync(Guid organizationId, string hostname, CancellationToken cancellationToken)
        {
            var domain = new MonitoredDomain(AccountId, organizationId, hostname, MonitoredDomain.DefaultPort, hostname[(hostname.IndexOf('.') + 1)..]);
            await using var context = Database.CreateContext();
            context.Add(domain);
            await context.SaveChangesAsync(cancellationToken);
            return domain.Id;
        }

        public async Task AddDomainsAsync(Guid organizationId, IEnumerable<string> hostnames, CancellationToken cancellationToken)
        {
            var domains = hostnames.Select(hostname =>
                new MonitoredDomain(AccountId, organizationId, hostname, MonitoredDomain.DefaultPort, hostname[(hostname.IndexOf('.') + 1)..]));
            await using var context = Database.CreateContext();
            context.MonitoredDomains.AddRange(domains);
            await context.SaveChangesAsync(cancellationToken);
        }

        public async Task<HttpClient> SignInAsync(string email, string role, CancellationToken cancellationToken, Guid? memberOf = null)
        {
            var userId = await TestUsers.CreateAsync(Factory, AccountId, email, role);
            if (memberOf is { } organizationId)
            {
                await using var context = Database.CreateContext();
                context.Add(new OrganizationMembership(AccountId, userId, organizationId));
                await context.SaveChangesAsync(cancellationToken);
            }

            var client = Factory.CreateHttpsClient();
            _clients.Add(client);
            (await FormClient.LoginAsync(client, email, TestUsers.Password, cancellationToken)).Dispose();
            return client;
        }

        /// <summary>One SSL snapshot expiring at <paramref name="notAfter"/> and two DNS snapshots, the second with changes.</summary>
        public async Task AddSnapshotsAsync(Guid domainId, DateTimeOffset notAfter, CancellationToken cancellationToken)
        {
            await using var context = Database.CreateContext();
            var domain = await context.MonitoredDomains.IgnoreQueryFilters().SingleAsync(d => d.Id == domainId, cancellationToken);
            var now = DateTimeOffset.UtcNow;
            context.Add(new SslCertificateSnapshot(
                domain, now,
                new SslCheckResult(true, null, $"CN={domain.Hostname}", "CN=Issuer", notAfter.AddDays(-80), notAfter, "AB12", [domain.Hostname], true, null, true),
                certificateChanged: false));
            var before = DnsRecordSet.Normalize([new("A", "192.0.2.1")]);
            var first = new DnsRecordSnapshot(domain, now.AddHours(-1), new DnsCheckResult(true, null, [new("A", "192.0.2.1")]), null, null);
            context.Add(first);
            context.Add(new DnsRecordSnapshot(
                domain, now, new DnsCheckResult(true, null, [new("A", "192.0.2.2")]), before, first.Fingerprint));
            await context.SaveChangesAsync(cancellationToken);
        }

        public async Task<Guid> AddAlertAsync(Guid domainId, string message, CancellationToken cancellationToken)
        {
            await using var context = Database.CreateContext();
            var domain = await context.MonitoredDomains.IgnoreQueryFilters().SingleAsync(d => d.Id == domainId, cancellationToken);
            var alert = new Alert(domain, new(AlertType.SslExpiration, AlertSeverity.Critical, message), DateTimeOffset.UtcNow);
            context.Add(alert);
            await context.SaveChangesAsync(cancellationToken);
            return alert.Id;
        }

        public async Task<AlertState> AlertStateAsync(Guid id, CancellationToken cancellationToken)
        {
            await using var context = Database.CreateContext();
            return (await context.Alerts.IgnoreQueryFilters().SingleAsync(a => a.Id == id, cancellationToken)).State;
        }

        public async Task<int> PendingChecksAsync(CancellationToken cancellationToken)
        {
            await using var context = Database.CreateContext();
            return await context.MonitoredDomains.IgnoreQueryFilters().CountAsync(d => d.CheckRequestedAt != null, cancellationToken);
        }

        public async Task<int> SnapshotCountAsync(CancellationToken cancellationToken)
        {
            await using var context = Database.CreateContext();
            return await context.SslCertificateSnapshots.IgnoreQueryFilters().CountAsync(cancellationToken)
                + await context.DnsRecordSnapshots.IgnoreQueryFilters().CountAsync(cancellationToken)
                + await context.DomainRegistrationSnapshots.IgnoreQueryFilters().CountAsync(cancellationToken);
        }

        public async Task<List<MonitoredDomain>> DomainsAsync(CancellationToken cancellationToken)
        {
            await using var context = Database.CreateContext();
            return await context.MonitoredDomains.IgnoreQueryFilters().AsNoTracking().ToListAsync(cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            _clients.ForEach(client => client.Dispose());
            await Factory.DisposeAsync();
            await Database.DisposeAsync();
        }
    }
}
