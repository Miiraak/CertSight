using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CertSight.Infrastructure.Tests.Tenancy;

/// <summary>MSP account A: organization A1 with a client member. MSP account B: organization B1.</summary>
[Trait("Category", "Integration")]
public sealed class OrganizationServiceTests : IAsyncLifetime
{
    private readonly MspAccount _accountA = new("MSP A", DateTimeOffset.UtcNow);
    private readonly MspAccount _accountB = new("MSP B", DateTimeOffset.UtcNow);
    private TestDatabase _database = null!;
    private Organization _a1 = null!;
    private Organization _b1 = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        (_a1, _b1) = (new(_accountA.Id, "Client A1"), new(_accountB.Id, "Client B1"));
        var client = new AppUser(_accountA.Id, "client@a1.example");

        await using var context = _database.CreateContext();
        context.AddRange(_accountA, _accountB, _a1, _b1, client, new OrganizationMembership(_accountA.Id, client.Id, _a1.Id));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task CreateAssignsTheTenantAccount()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = AdminOf(_accountA);
        await using var context = _database.CreateContext(tenant);

        var created = await new OrganizationService(context, tenant, NullLogger<OrganizationService>.Instance)
            .CreateAsync("  Client A2 ", new OrganizationProfile { ContactEmail = "support@example.com", City = "Lausanne" }, cancellationToken);

        await using var check = _database.CreateContext(tenant);
        var saved = await check.Organizations.SingleAsync(o => o.Id == created.Id, cancellationToken);
        Assert.Equal((_accountA.Id, "Client A2"), (saved.MspAccountId, saved.Name));
        Assert.Equal(("support@example.com", "Lausanne"), (saved.ContactEmail, saved.City));
    }

    [Fact]
    public async Task CreateWithoutTenantIsRefused()
    {
        var tenant = TestTenant.None();
        await using var context = _database.CreateContext(tenant);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new OrganizationService(context, tenant, NullLogger<OrganizationService>.Instance).CreateAsync("Client", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OrganizationOfAnotherAccountIsNotFound()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = AdminOf(_accountA);
        await using var context = _database.CreateContext(tenant);
        var service = new OrganizationService(context, tenant, NullLogger<OrganizationService>.Instance);

        var list = await service.ListAsync(cancellationToken);
        var found = await service.FindAsync(_b1.Id, cancellationToken);
        var renamed = await service.RenameAsync(_b1.Id, "Hijacked", cancellationToken);
        var updated = await service.UpdateAsync(_b1.Id, "Hijacked", new OrganizationProfile { Notes = "injected" }, cancellationToken);
        var deleted = await service.DeleteAsync(_b1.Id, cancellationToken);

        Assert.Equal([_a1.Id], list.Select(o => o.Id));
        Assert.Null(found);
        Assert.False(renamed);
        Assert.False(updated);
        Assert.Equal(OrganizationDeletionResult.NotFound, deleted);
        await using var check = _database.CreateContext(AdminOf(_accountB));
        Assert.Equal("Client B1", (await check.Organizations.SingleAsync(cancellationToken)).Name);
    }

    [Fact]
    public async Task DeleteRemovesMemberships()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = AdminOf(_accountA);
        await using var context = _database.CreateContext(tenant);

        var result = await new OrganizationService(context, tenant, NullLogger<OrganizationService>.Instance).DeleteAsync(_a1.Id, cancellationToken);

        await using var check = _database.CreateContext(tenant);
        Assert.Equal(OrganizationDeletionResult.Deleted, result);
        Assert.False(await check.Organizations.AnyAsync(cancellationToken));
        Assert.False(await check.OrganizationMemberships.AnyAsync(cancellationToken));
    }

    private static TenantContext AdminOf(MspAccount account) => TestTenant.For(account.Id, Guid.CreateVersion7(), Roles.MspAdmin);
}
