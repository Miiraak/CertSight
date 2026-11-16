using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Tests.Persistence;

[Trait("Category", "Integration")]
public sealed class DatabaseMigrationTests
{
    [Fact]
    public async Task MigrationsApplyToEmptyDatabase()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = TestDatabase.Create();
        await using var context = database.CreateContext();

        await context.Database.MigrateAsync(cancellationToken);

        Assert.Empty(await context.Database.GetPendingMigrationsAsync(cancellationToken));
        Assert.Equal(
            context.Database.GetMigrations(),
            await context.Database.GetAppliedMigrationsAsync(cancellationToken));
    }
}
