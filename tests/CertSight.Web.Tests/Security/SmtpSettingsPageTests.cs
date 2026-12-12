using System.Net;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Tenancy;
using CertSight.Infrastructure.Tests;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CertSight.Web.Tests.Security;

[Trait("Category", "Integration")]
public sealed class SmtpSettingsPageTests
{
    [Fact]
    public async Task MissingSharedKeysExplainsConfigurationBeforeAndAfterSaving()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var admin = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(admin, "MSP", "admin@example.com", TestUsers.Password, cancellationToken)).Dispose();

        var page = WebUtility.HtmlDecode(await admin.GetStringAsync("/settings/smtp", cancellationToken));
        Assert.Contains("DataProtection__KeysPath", page, StringComparison.Ordinal);
        Assert.Contains("docs/development.md §2.3", page, StringComparison.Ordinal);
        using var response = await FormClient.SubmitAsync(admin, "/settings/smtp", "save-smtp",
        [
            new("Input.Host", "smtp.example.com"),
            new("Input.Port", "25"),
            new("Input.Security", "None"),
            new("Input.Sender", "sender@example.com"),
            new("Input.Username", "login"),
            new("Input.Password", "secret-for-test"),
        ], cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Contains("Enregistrement impossible", html, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-for-test", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AdminCanSaveSettingsWithoutEverRedisplayingPassword()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString, smtpKeysPath: "/configured/keys");
        using var admin = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(admin, "MSP", "admin@example.com", TestUsers.Password, cancellationToken)).Dispose();
        var initialPage = WebUtility.HtmlDecode(await admin.GetStringAsync("/settings/smtp", cancellationToken));
        Assert.Contains("Aucun (non chiffré)", initialPage, StringComparison.Ordinal);
        using var response = await FormClient.SubmitAsync(admin, "/settings/smtp", "save-smtp",
        [
            new("Input.Host", "smtp.example.com"),
            new("Input.Port", "587"),
            new("Input.Security", "StartTls"),
            new("Input.Sender", "sender@example.com"),
            new("Input.Username", "login"),
            new("Input.Password", "secret-for-test"),
        ], cancellationToken);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Contains("Paramètres SMTP enregistrés", html, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-for-test", html, StringComparison.Ordinal);
        var page = await admin.GetStringAsync("/settings/smtp", cancellationToken);
        Assert.DoesNotContain("secret-for-test", page, StringComparison.Ordinal);
        using var queued = await FormClient.SubmitAsync(admin, "/settings/smtp", "test-smtp",
            [new("TestInput.Recipient", "test@example.com")], cancellationToken);
        Assert.Contains("Message de test mis en file", WebUtility.HtmlDecode(await queued.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        await using var context = database.CreateContext();
        var accountId = (await context.MspAccounts.SingleAsync(cancellationToken)).Id;
        var tenant = new TenantContext(Options.Create(new IdentityOptions()));
        tenant.SetSystem(accountId);
        await using var tenantContext = database.CreateContext(tenant);
        var settings = await tenantContext.SmtpSettings.SingleAsync(cancellationToken);
        Assert.NotNull(settings.ProtectedPassword);
        Assert.DoesNotContain("secret-for-test", settings.ProtectedPassword, StringComparison.Ordinal);
        Assert.Equal("test@example.com", (await tenantContext.NotificationMessages.SingleAsync(cancellationToken)).Recipient);

        var history = WebUtility.HtmlDecode(await admin.GetStringAsync("/settings/smtp", cancellationToken));
        Assert.Contains("Derniers envois", history, StringComparison.Ordinal);
        Assert.Contains("en attente d'envoi", history, StringComparison.Ordinal);
        using var throttled = await FormClient.SubmitAsync(admin, "/settings/smtp", "test-smtp",
            [new("TestInput.Recipient", "test@example.com")], cancellationToken);
        Assert.Contains("patientez une minute", WebUtility.HtmlDecode(await throttled.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);

        using var unconfirmed = await FormClient.SubmitAsync(admin, "/settings/smtp", "delete-smtp", [], cancellationToken);
        Assert.Contains("Cochez la confirmation", WebUtility.HtmlDecode(await unconfirmed.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        using var deleted = await FormClient.SubmitAsync(admin, "/settings/smtp", "delete-smtp", [new("confirm", "true")], cancellationToken);
        Assert.Contains("Paramètres SMTP supprimés", WebUtility.HtmlDecode(await deleted.Content.ReadAsStringAsync(cancellationToken)), StringComparison.Ordinal);
        Assert.Empty(await tenantContext.SmtpSettings.ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task OperatorCannotAccessSmtpSettings()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var factory = new CertSightWebApplicationFactory(database.ConnectionString);
        using var admin = factory.CreateHttpsClient();
        using var user = factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(admin, "MSP", "admin@example.com", TestUsers.Password, cancellationToken)).Dispose();
        await using (var context = database.CreateContext())
        {
            var accountId = (await context.MspAccounts.SingleAsync(cancellationToken)).Id;
            await TestUsers.CreateAsync(factory, accountId, "operator@example.com", Roles.MspOperator);
        }

        (await FormClient.LoginAsync(user, "operator@example.com", TestUsers.Password, cancellationToken)).Dispose();
        using var response = await user.GetAsync("/settings/smtp", cancellationToken);
        Assert.Equal("/Account/AccessDenied", FormClient.RedirectPath(response));
    }
}
