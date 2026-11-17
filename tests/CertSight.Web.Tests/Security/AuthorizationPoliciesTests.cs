using System.Security.Claims;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tests;
using CertSight.Web.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace CertSight.Web.Tests.Security;

[Trait("Category", "Integration")]
public sealed class AuthorizationPoliciesTests
{
    [Fact]
    public async Task UserPrincipalCarriesMspAccountAndRole()
    {
        await using var scenario = await Scenario.CreateAsync(TestContext.Current.CancellationToken);

        var operatorOfA = scenario.OperatorOfA;

        Assert.Equal(scenario.AccountA.Id.ToString(), operatorOfA.FindFirstValue(CertSightClaimTypes.MspAccountId));
        Assert.True(operatorOfA.IsInRole(Roles.MspOperator));
    }

    [Fact]
    public async Task RolePoliciesFollowTheRoleHierarchy()
    {
        await using var scenario = await Scenario.CreateAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            (true, false, false, true, true, false),
            (await scenario.AuthorizeAsync(scenario.AdminOfA, AuthorizationPolicies.RequireMspAdmin),
             await scenario.AuthorizeAsync(scenario.OperatorOfA, AuthorizationPolicies.RequireMspAdmin),
             await scenario.AuthorizeAsync(scenario.ClientOfA, AuthorizationPolicies.RequireMspAdmin),
             await scenario.AuthorizeAsync(scenario.AdminOfA, AuthorizationPolicies.RequireMspOperator),
             await scenario.AuthorizeAsync(scenario.OperatorOfA, AuthorizationPolicies.RequireMspOperator),
             await scenario.AuthorizeAsync(scenario.ClientOfA, AuthorizationPolicies.RequireMspOperator)));
    }

    [Fact]
    public async Task MspUsersAccessOnlyOrganizationsOfTheirAccount()
    {
        await using var scenario = await Scenario.CreateAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            (true, false, true, false),
            (await scenario.AuthorizeOrganizationAsync(scenario.AdminOfA, scenario.MemberOrganizationOfA.Id),
             await scenario.AuthorizeOrganizationAsync(scenario.AdminOfA, scenario.OrganizationOfB.Id),
             await scenario.AuthorizeOrganizationAsync(scenario.OperatorOfA, scenario.OtherOrganizationOfA.Id),
             await scenario.AuthorizeOrganizationAsync(scenario.OperatorOfA, scenario.OrganizationOfB.Id)));
    }

    [Fact]
    public async Task ClientUsersAccessOnlyOrganizationsOfTheirMemberships()
    {
        await using var scenario = await Scenario.CreateAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            (true, false, false),
            (await scenario.AuthorizeOrganizationAsync(scenario.ClientOfA, scenario.MemberOrganizationOfA.Id),
             await scenario.AuthorizeOrganizationAsync(scenario.ClientOfA, scenario.OtherOrganizationOfA.Id),
             await scenario.AuthorizeOrganizationAsync(scenario.ClientOfA, scenario.OrganizationOfB.Id)));
    }

    /// <summary>
    /// MSP account A (admin, operator, client user member of one of its two organizations) and MSP account B (one organization).
    /// </summary>
    private sealed class Scenario : IAsyncDisposable
    {
        private readonly TestDatabase _database;
        private readonly CertSightWebApplicationFactory _factory;

        private Scenario(TestDatabase database)
        {
            _database = database;
            _factory = new CertSightWebApplicationFactory(database.ConnectionString);
        }

        public MspAccount AccountA { get; } = new("MSP A", DateTimeOffset.UtcNow);

        public MspAccount AccountB { get; } = new("MSP B", DateTimeOffset.UtcNow);

        public Organization MemberOrganizationOfA { get; private set; } = null!;

        public Organization OtherOrganizationOfA { get; private set; } = null!;

        public Organization OrganizationOfB { get; private set; } = null!;

        public ClaimsPrincipal AdminOfA { get; private set; } = null!;

        public ClaimsPrincipal OperatorOfA { get; private set; } = null!;

        public ClaimsPrincipal ClientOfA { get; private set; } = null!;

        public static async Task<Scenario> CreateAsync(CancellationToken cancellationToken)
        {
            var scenario = new Scenario(await TestDatabase.CreateMigratedAsync(cancellationToken));
            await scenario.SeedAsync(cancellationToken);
            return scenario;
        }

        public async Task<bool> AuthorizeAsync(ClaimsPrincipal user, string policy) =>
            (await _factory.Services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, policy)).Succeeded;

        public async Task<bool> AuthorizeOrganizationAsync(ClaimsPrincipal user, Guid organizationId) =>
            (await _factory.Services.GetRequiredService<IAuthorizationService>()
                .AuthorizeAsync(user, organizationId, AuthorizationPolicies.RequireOrganizationAccess)).Succeeded;

        public async ValueTask DisposeAsync()
        {
            await _factory.DisposeAsync();
            await _database.DisposeAsync();
        }

        private async Task SeedAsync(CancellationToken cancellationToken)
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<CertSightDbContext>();
            MemberOrganizationOfA = new Organization(AccountA.Id, "Client A1");
            OtherOrganizationOfA = new Organization(AccountA.Id, "Client A2");
            OrganizationOfB = new Organization(AccountB.Id, "Client B1");
            dbContext.AddRange(AccountA, AccountB, MemberOrganizationOfA, OtherOrganizationOfA, OrganizationOfB);
            await dbContext.SaveChangesAsync(cancellationToken);

            AdminOfA = await CreateUserAsync(scope.ServiceProvider, "admin@a.ch", Roles.MspAdmin);
            OperatorOfA = await CreateUserAsync(scope.ServiceProvider, "operator@a.ch", Roles.MspOperator);
            ClientOfA = await CreateUserAsync(scope.ServiceProvider, "client@a.ch", Roles.ClientUser);

            var clientId = Guid.Parse(ClientOfA.FindFirstValue(ClaimTypes.NameIdentifier)!);
            dbContext.Add(new OrganizationMembership(AccountA.Id, clientId, MemberOrganizationOfA.Id));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        private async Task<ClaimsPrincipal> CreateUserAsync(IServiceProvider services, string email, string role)
        {
            var userManager = services.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser(AccountA.Id, email) { Email = email };
            Assert.True((await userManager.CreateAsync(user)).Succeeded);
            Assert.True((await userManager.AddToRoleAsync(user, role)).Succeeded);
            return await services.GetRequiredService<SignInManager<AppUser>>().CreateUserPrincipalAsync(user);
        }
    }
}
