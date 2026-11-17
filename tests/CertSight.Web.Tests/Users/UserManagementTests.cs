using System.Collections.Concurrent;
using System.Net;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Tests;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CertSight.Web.Tests.Users;

[Trait("Category", "Integration")]
public sealed class UserManagementTests
{
    private const string AdminEmail = "admin@contoso.ch";
    private const string ClientEmail = "client@contoso.ch";
    private const string InitialPassword = "Initial-Password-1";
    private const string NewPassword = "Brand-New-Password-2";

    [Fact]
    public async Task CreatedClientUserMustChangeInitialPasswordAtFirstSignIn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var organizationId = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        using var client = scenario.Factory.CreateHttpsClient();

        using var created = await CreateUserAsync(scenario.Admin, ClientEmail, InitialPassword, Roles.ClientUser, [organizationId], cancellationToken);
        var list = await GetPageAsync(scenario.Admin, "/users", cancellationToken);
        (await FormClient.LoginAsync(client, ClientEmail, InitialPassword, cancellationToken)).Dispose();
        using var homeBeforeChange = await client.GetAsync("/", cancellationToken);
        using var wrongCurrent = await ChangePasswordAsync(client, "Wrong-Password-99", NewPassword, cancellationToken);
        using var unchanged = await ChangePasswordAsync(client, InitialPassword, InitialPassword, cancellationToken);
        using var homeAfterUnchanged = await client.GetAsync("/", cancellationToken);
        using var changed = await ChangePasswordAsync(client, InitialPassword, NewPassword, cancellationToken);
        using var homeAfterChange = await client.GetAsync("/", cancellationToken);

        Assert.Equal("/users", FormClient.RedirectPath(created));
        Assert.Contains(ClientEmail, list, StringComparison.Ordinal);
        Assert.Contains("Client A1", list, StringComparison.Ordinal);
        Assert.Equal("/Account/ChangePassword", FormClient.RedirectPath(homeBeforeChange));
        Assert.Contains("Le mot de passe actuel est incorrect.", await ReadAsync(wrongCurrent, cancellationToken), StringComparison.Ordinal);
        Assert.Contains("doit être différent du mot de passe actuel", await ReadAsync(unchanged, cancellationToken), StringComparison.Ordinal);
        Assert.Equal("/Account/ChangePassword", FormClient.RedirectPath(homeAfterUnchanged));
        Assert.Equal("/", FormClient.RedirectPath(changed));
        Assert.Equal(HttpStatusCode.OK, homeAfterChange.StatusCode);
        await using var context = scenario.Database.CreateContext();
        var user = await context.Users.SingleAsync(u => u.Email == ClientEmail, cancellationToken);
        var membership = await context.OrganizationMemberships.IgnoreQueryFilters().SingleAsync(cancellationToken);
        Assert.Equal((scenario.AccountId, false, user.Id, organizationId), (user.MspAccountId, user.MustChangePassword, membership.AppUserId, membership.OrganizationId));
    }

    [Fact]
    public async Task OperatorCannotBeAttachedToOrganizations()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var organizationId = await scenario.AddOrganizationAsync("Client A1", cancellationToken);

        using var response = await CreateUserAsync(scenario.Admin, "operator@contoso.ch", InitialPassword, Roles.MspOperator, [organizationId], cancellationToken);
        using var created = await CreateUserAsync(scenario.Admin, "operator@contoso.ch", InitialPassword, Roles.MspOperator, [], cancellationToken);

        Assert.Contains("Seuls les utilisateurs clients", await ReadAsync(response, cancellationToken), StringComparison.Ordinal);
        Assert.Equal("/users", FormClient.RedirectPath(created));
        await using var context = scenario.Database.CreateContext();
        var operatorId = (await context.Users.SingleAsync(u => u.Email == "operator@contoso.ch", cancellationToken)).Id;
        Assert.Equal(
            Roles.MspOperator,
            await context.UserRoles.Where(ur => ur.UserId == operatorId).Join(context.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name).SingleAsync(cancellationToken));
        Assert.False(await context.OrganizationMemberships.IgnoreQueryFilters().AnyAsync(cancellationToken));
    }

    [Fact]
    public async Task AdminReplacesOrganizationsOfClientUser()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var a1 = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var a2 = await scenario.AddOrganizationAsync("Client A2", cancellationToken);
        var clientId = await TestUsers.CreateAsync(scenario.Factory, scenario.AccountId, ClientEmail, Roles.ClientUser);

        using var both = await SetOrganizationsAsync(scenario.Admin, clientId, [a1, a2], cancellationToken);
        var afterBoth = await scenario.MembershipsAsync(cancellationToken);
        using var second = await SetOrganizationsAsync(scenario.Admin, clientId, [a2], cancellationToken);

        Assert.Equal("/users", FormClient.RedirectPath(both));
        Assert.Equal([a1, a2], afterBoth.Order());
        Assert.Equal("/users", FormClient.RedirectPath(second));
        Assert.Equal([a2], await scenario.MembershipsAsync(cancellationToken));
    }

    [Fact]
    public async Task DisabledUserCannotSignInAndLosesOpenSessionUntilReenabled()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        // Revalidate sessions on every request instead of every minute.
        await using var scenario = await Scenario.CreateAsync(
            cancellationToken, services => services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero));
        var clientId = await TestUsers.CreateAsync(scenario.Factory, scenario.AccountId, ClientEmail, Roles.ClientUser);
        using var session = scenario.Factory.CreateHttpsClient();
        using var later = scenario.Factory.CreateHttpsClient();
        (await FormClient.LoginAsync(session, ClientEmail, TestUsers.Password, cancellationToken)).Dispose();
        using var before = await session.GetAsync("/", cancellationToken);

        using var disabled = await SetDisabledAsync(scenario.Admin, clientId, true, cancellationToken);
        using var afterDisable = await session.GetAsync("/", cancellationToken);
        using var refusedLogin = await FormClient.LoginAsync(later, ClientEmail, TestUsers.Password, cancellationToken);
        var list = await GetPageAsync(scenario.Admin, "/users", cancellationToken);
        using var enabled = await SetDisabledAsync(scenario.Admin, clientId, false, cancellationToken);
        using var acceptedLogin = await FormClient.LoginAsync(later, ClientEmail, TestUsers.Password, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal("/users", FormClient.RedirectPath(disabled));
        Assert.Equal("/Account/Login", FormClient.RedirectPath(afterDisable));
        Assert.Contains("Adresse e-mail ou mot de passe incorrect.", await ReadAsync(refusedLogin, cancellationToken), StringComparison.Ordinal);
        Assert.Contains("Désactivé", list, StringComparison.Ordinal);
        Assert.Equal("/users", FormClient.RedirectPath(enabled));
        Assert.Equal("/", FormClient.RedirectPath(acceptedLogin));
    }

    [Fact]
    public async Task AdminCannotDisableOwnAccount()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        await using var context = scenario.Database.CreateContext();
        var adminId = (await context.Users.SingleAsync(cancellationToken)).Id;

        var page = await GetPageAsync(scenario.Admin, $"/users/{adminId}", cancellationToken);
        using var response = await SetDisabledAsync(scenario.Admin, adminId, true, cancellationToken, tokenPath: "/users/new");

        Assert.DoesNotContain("Désactiver", page, StringComparison.Ordinal);
        Assert.InRange((int)response.StatusCode, 400, 499);
        Assert.False((await context.Users.AsNoTracking().SingleAsync(cancellationToken)).IsDisabled);
    }

    [Fact]
    public async Task UsersAndOrganizationsOfAnotherMspAccountAreNotFound()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var organizationOfA = await scenario.AddOrganizationAsync("Client A1", cancellationToken);
        var clientOfA = await TestUsers.CreateAsync(scenario.Factory, scenario.AccountId, ClientEmail, Roles.ClientUser);
        using var adminOfB = scenario.Factory.CreateHttpsClient();
        (await FormClient.RegisterAsync(adminOfB, "Fabrikam", "admin@fabrikam.ch", TestUsers.Password, cancellationToken)).Dispose();
        (await CreateUserAsync(adminOfB, "client@fabrikam.ch", InitialPassword, Roles.ClientUser, [], cancellationToken)).Dispose();
        await using var context = scenario.Database.CreateContext();
        var clientOfB = (await context.Users.SingleAsync(u => u.Email == "client@fabrikam.ch", cancellationToken)).Id;

        var listOfB = await GetPageAsync(adminOfB, "/users", cancellationToken);
        using var page = await adminOfB.GetAsync($"/users/{clientOfA}", cancellationToken);
        using var disable = await SetDisabledAsync(adminOfB, clientOfA, true, cancellationToken, tokenPath: "/users/new");
        using var attach = await SetOrganizationsAsync(adminOfB, clientOfB, [organizationOfA], cancellationToken);
        using var create = await CreateUserAsync(adminOfB, "other@fabrikam.ch", InitialPassword, Roles.ClientUser, [organizationOfA], cancellationToken);

        Assert.DoesNotContain(ClientEmail, listOfB, StringComparison.Ordinal);
        Assert.DoesNotContain(AdminEmail, listOfB, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        Assert.InRange((int)disable.StatusCode, 400, 499);
        Assert.Contains("Une organisation sélectionnée est introuvable.", await ReadAsync(attach, cancellationToken), StringComparison.Ordinal);
        Assert.Contains("Une organisation sélectionnée est introuvable.", await ReadAsync(create, cancellationToken), StringComparison.Ordinal);
        Assert.False((await context.Users.SingleAsync(u => u.Id == clientOfA, cancellationToken)).IsDisabled);
        Assert.False(await context.Users.AnyAsync(u => u.Email == "other@fabrikam.ch", cancellationToken));
        Assert.False(await context.OrganizationMemberships.IgnoreQueryFilters().AnyAsync(cancellationToken));
    }

    [Theory]
    [InlineData(Roles.MspOperator)]
    [InlineData(Roles.ClientUser)]
    public async Task OnlyMspAdminsCanManageUsers(string role)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await Scenario.CreateAsync(cancellationToken);
        var userId = await TestUsers.CreateAsync(scenario.Factory, scenario.AccountId, "user@contoso.ch", role);
        using var user = scenario.Factory.CreateHttpsClient();
        (await FormClient.LoginAsync(user, "user@contoso.ch", TestUsers.Password, cancellationToken)).Dispose();

        var redirects = new List<string?>();
        foreach (var path in (string[])["/users", "/users/new", $"/users/{userId}"])
        {
            using var response = await user.GetAsync(path, cancellationToken);
            redirects.Add(FormClient.RedirectPath(response));
        }

        Assert.All(redirects, redirect => Assert.Equal("/Account/AccessDenied", redirect));
    }

    [Fact]
    public async Task AdministrationOperationsAreLogged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var logs = new LogCapture();
        await using var scenario = await Scenario.CreateAsync(cancellationToken, logs.Register);
        var organizationId = await scenario.AddOrganizationAsync("Client A1", cancellationToken);

        (await CreateUserAsync(scenario.Admin, ClientEmail, InitialPassword, Roles.ClientUser, [], cancellationToken)).Dispose();
        await using var context = scenario.Database.CreateContext();
        var clientId = (await context.Users.SingleAsync(u => u.Email == ClientEmail, cancellationToken)).Id;
        var adminId = (await context.Users.SingleAsync(u => u.Email == AdminEmail, cancellationToken)).Id;
        (await SetOrganizationsAsync(scenario.Admin, clientId, [organizationId], cancellationToken)).Dispose();
        (await SetDisabledAsync(scenario.Admin, clientId, true, cancellationToken)).Dispose();
        (await SetDisabledAsync(scenario.Admin, clientId, false, cancellationToken)).Dispose();

        Assert.Equal(
            [
                $"User {clientId} created with role ClientUser and 0 organizations by {adminId} in MSP account {scenario.AccountId}.",
                $"Organizations of user {clientId} set to 1 organizations by {adminId} in MSP account {scenario.AccountId}.",
                $"User {clientId} disabled by {adminId} in MSP account {scenario.AccountId}.",
                $"User {clientId} enabled by {adminId} in MSP account {scenario.AccountId}.",
            ],
            logs.Messages);
    }

    private static Task<HttpResponseMessage> CreateUserAsync(
        HttpClient admin, string email, string password, string role, Guid[] organizationIds, CancellationToken cancellationToken) =>
        FormClient.SubmitAsync(admin, "/users/new", "create-user",
        [
            new("Input.Email", email),
            new("Input.Password", password),
            new("Input.Role", role),
            .. OrganizationFields(organizationIds),
        ], cancellationToken);

    private static Task<HttpResponseMessage> SetOrganizationsAsync(
        HttpClient admin, Guid userId, Guid[] organizationIds, CancellationToken cancellationToken) =>
        FormClient.SubmitAsync(admin, $"/users/{userId}", "user-organizations", OrganizationFields(organizationIds), cancellationToken);

    private static Task<HttpResponseMessage> SetDisabledAsync(
        HttpClient admin, Guid userId, bool disabled, CancellationToken cancellationToken, string? tokenPath = null) =>
        FormClient.SubmitAsync(admin, $"/users/{userId}", disabled ? "disable-user" : "enable-user", [], cancellationToken, tokenPath);

    private static Task<HttpResponseMessage> ChangePasswordAsync(
        HttpClient client, string currentPassword, string newPassword, CancellationToken cancellationToken) =>
        FormClient.SubmitAsync(client, "/Account/ChangePassword", "change-password",
        [
            new("Input.CurrentPassword", currentPassword),
            new("Input.NewPassword", newPassword),
            new("Input.ConfirmPassword", newPassword),
        ], cancellationToken);

    private static IEnumerable<KeyValuePair<string, string>> OrganizationFields(Guid[] organizationIds) =>
        organizationIds.SelectMany((id, i) => new KeyValuePair<string, string>[]
        {
            new($"Input.Organizations[{i}].Id", id.ToString()),
            new($"Input.Organizations[{i}].Selected", "true"),
        });

    private static async Task<string> GetPageAsync(HttpClient client, string path, CancellationToken cancellationToken) =>
        WebUtility.HtmlDecode(await client.GetStringAsync(path, cancellationToken));

    private static async Task<string> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken));

    /// <summary>MSP account "Contoso IT" and its signed-in administrator.</summary>
    private sealed class Scenario : IAsyncDisposable
    {
        private Scenario(TestDatabase database, CertSightWebApplicationFactory factory)
        {
            Database = database;
            Factory = factory;
            Admin = factory.CreateHttpsClient();
        }

        public TestDatabase Database { get; }

        public CertSightWebApplicationFactory Factory { get; }

        public HttpClient Admin { get; }

        public Guid AccountId { get; private set; }

        public static async Task<Scenario> CreateAsync(CancellationToken cancellationToken, Action<IServiceCollection>? configureTestServices = null)
        {
            var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
            var scenario = new Scenario(database, new CertSightWebApplicationFactory(database.ConnectionString, configureTestServices: configureTestServices));
            (await FormClient.RegisterAsync(scenario.Admin, "Contoso IT", AdminEmail, TestUsers.Password, cancellationToken)).Dispose();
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

        public async Task<List<Guid>> MembershipsAsync(CancellationToken cancellationToken)
        {
            await using var context = Database.CreateContext();
            return await context.OrganizationMemberships.IgnoreQueryFilters().Select(m => m.OrganizationId).ToListAsync(cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            Admin.Dispose();
            await Factory.DisposeAsync();
            await Database.DisposeAsync();
        }
    }

    /// <summary>Records the information messages of <see cref="UserManagementService"/>.</summary>
    private sealed class LogCapture : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _messages = new();

        public IReadOnlyList<string> Messages => [.. _messages];

        public void Register(IServiceCollection services)
        {
            services.AddSingleton<ILoggerProvider>(this);
            services.Configure<LoggerFilterOptions>(options => options.Rules.Add(
                new LoggerFilterRule(typeof(LogCapture).FullName, typeof(UserManagementService).FullName, LogLevel.Information, null)));
        }

        public ILogger CreateLogger(string categoryName) =>
            categoryName == typeof(UserManagementService).FullName ? new Logger(_messages) : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public void Dispose()
        {
        }

        private sealed class Logger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                messages.Enqueue(formatter(state, exception));
        }
    }
}
