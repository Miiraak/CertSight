using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Persistence;
using CertSight.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CertSight.Infrastructure.Tests;

/// <summary>
/// Dedicated PostgreSQL database, unique per test, created by the test (e.g. by migrations) and dropped on dispose.
/// Server from the <c>ConnectionStrings__CertSight</c> environment variable,
/// or the development container described in docs/development.md.
/// </summary>
internal sealed class TestDatabase : IAsyncDisposable
{
    private const string DefaultConnectionString =
        "Host=localhost;Port=5432;Database=certsight;Username=certsight;Password=certsight";

    private TestDatabase(string connectionString) => ConnectionString = connectionString;

    public string ConnectionString { get; }

    public static TestDatabase Create()
    {
        var server = Environment.GetEnvironmentVariable("ConnectionStrings__CertSight") ?? DefaultConnectionString;
        var builder = new NpgsqlConnectionStringBuilder(server)
        {
            Database = $"certsight_test_{Guid.NewGuid():N}",
        };

        return new TestDatabase(builder.ConnectionString);
    }

    public static async Task<TestDatabase> CreateMigratedAsync(CancellationToken cancellationToken)
    {
        var database = Create();
        await using var context = database.CreateContext();
        await context.Database.MigrateAsync(cancellationToken);
        return database;
    }

    /// <summary>Context of the given tenant; without one, tenant-owned queries return nothing.</summary>
    public CertSightDbContext CreateContext(ITenantContext? tenant = null) =>
        new(new DbContextOptionsBuilder<CertSightDbContext>().UseNpgsql(ConnectionString).Options,
            tenant ?? new TenantContext(Options.Create(new IdentityOptions())));

    public async ValueTask DisposeAsync()
    {
        await using var context = CreateContext();
        await context.Database.EnsureDeletedAsync();
    }
}
