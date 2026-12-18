using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CertSight.Infrastructure.Tests.Persistence;

[Trait("Category", "Integration")]
public sealed class DatabaseMigrationTests
{
    private const string InitialSchema = "20261218140834_InitialSchema";

    private static readonly string _fixtures = Path.Combine(AppContext.BaseDirectory, "Persistence", "Fixtures");

    [Fact]
    public async Task MigrationsApplyToEmptyDatabase()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync(cancellationToken);
        await using var context = database.CreateContext();

        await context.Database.MigrateAsync(cancellationToken);

        Assert.Equal(InitialSchema, context.Database.GetMigrations().First());
        Assert.Equal(context.Database.GetMigrations(), await context.Database.GetAppliedMigrationsAsync(cancellationToken));
    }

    [Fact]
    public async Task BetaDatabaseIsRebaselinedToTheSameSchemaWithoutDataLoss()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fresh = await TestDatabase.CreateMigratedAsync(cancellationToken);
        await using var beta = await CreateBetaDatabaseAsync(cancellationToken);
        var accountId = Guid.CreateVersion7();
        var domainId = Guid.CreateVersion7();
        await ExecuteAsync(beta, $"""
            INSERT INTO "MspAccounts" ("Id", "Name", "CreatedAt") VALUES ('{accountId}', 'MSP', now());
            INSERT INTO "Organizations" ("Id", "MspAccountId", "Name") VALUES ('{domainId}', '{accountId}', 'Client');
            INSERT INTO "MonitoredDomains" ("Id", "MspAccountId", "OrganizationId", "Hostname", "Port", "RegistrableDomain", "IsEnabled")
            VALUES ('{domainId}', '{accountId}', '{domainId}', 'www.client.ch', 443, 'client.ch', true);
            INSERT INTO "SslCertificateSnapshots" ("Id", "MspAccountId", "MonitoredDomainId", "CheckedAt", "Succeeded",
                "SubjectAlternativeNames", "ChainValid", "HostnameMatches", "CertificateChanged")
            VALUES ('{Guid.CreateVersion7()}', '{accountId}', '{domainId}', now(), true, ARRAY[]::text[], true, true, false);
            """, cancellationToken);

        await RunScriptAsync(beta, "upgrade-from-beta.sql", cancellationToken);
        await RunScriptAsync(beta, "upgrade-from-beta.sql", cancellationToken);
        await using var upgraded = beta.CreateContext(TestTenant.For(accountId, Guid.NewGuid(), Roles.MspAdmin));
        await upgraded.Database.MigrateAsync(cancellationToken);

        Assert.Equal(upgraded.Database.GetMigrations(), await upgraded.Database.GetAppliedMigrationsAsync(cancellationToken));
        var domain = await upgraded.MonitoredDomains.SingleAsync(cancellationToken);
        Assert.Equal((domainId, TlsMode.Direct), (domain.Id, domain.TlsMode));
        var snapshot = await upgraded.SslCertificateSnapshots.SingleAsync(cancellationToken);
        Assert.Empty(snapshot.Chain);
        Assert.Empty(snapshot.Endpoints);
        Assert.Equal(await SchemaAsync(fresh, cancellationToken), await SchemaAsync(beta, cancellationToken));
    }

    [Theory]
    [InlineData("""DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261128125128_ImproveSmtpDelivery'""", "Historique de migrations inattendu")]
    [InlineData("""DROP INDEX "IX_Alerts_MspAccountId_State" """, "ne correspond pas à la v0.9.2-beta")]
    public async Task UnexpectedBetaDatabaseIsLeftUnchanged(string change, string message)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var beta = await CreateBetaDatabaseAsync(cancellationToken);
        await ExecuteAsync(beta, change, cancellationToken);
        var before = await SchemaAsync(beta, cancellationToken);

        var error = await Assert.ThrowsAsync<PostgresException>(() => RunScriptAsync(beta, "upgrade-from-beta.sql", cancellationToken));

        Assert.Contains(message, error.MessageText, StringComparison.Ordinal);
        Assert.Equal(before, await SchemaAsync(beta, cancellationToken));
        await using var context = beta.CreateContext();
        Assert.DoesNotContain(InitialSchema, await context.Database.GetAppliedMigrationsAsync(cancellationToken));
    }

    private static async Task<TestDatabase> CreateBetaDatabaseAsync(CancellationToken cancellationToken)
    {
        var database = await TestDatabase.CreateAsync(cancellationToken);
        await RunScriptAsync(database, "beta-schema.sql", cancellationToken);
        return database;
    }

    private static async Task RunScriptAsync(TestDatabase database, string file, CancellationToken cancellationToken) =>
        await ExecuteAsync(database, await File.ReadAllTextAsync(Path.Combine(_fixtures, file), cancellationToken), cancellationToken);

    private static async Task ExecuteAsync(TestDatabase database, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Columns, defaults, indexes, constraints and seeded roles, excluding the migration history.</summary>
    private static async Task<List<string>> SchemaAsync(TestDatabase database, CancellationToken cancellationToken)
    {
        const string Query = """
            SELECT item FROM (
                SELECT format('column %s.%s %s %s %s %s', c.table_name, c.column_name, c.udt_name,
                    coalesce(c.character_maximum_length::text, ''), c.is_nullable, coalesce(c.column_default, '')) AS item
                FROM information_schema.columns c
                WHERE c.table_schema = 'public' AND c.table_name <> '__EFMigrationsHistory'
                UNION ALL
                SELECT format('index %s', i.indexdef) FROM pg_indexes i
                WHERE i.schemaname = 'public' AND i.tablename <> '__EFMigrationsHistory'
                UNION ALL
                SELECT format('constraint %s %s %s', con.conrelid::regclass, con.conname, pg_get_constraintdef(con.oid))
                FROM pg_constraint con JOIN pg_namespace n ON n.oid = con.connamespace
                WHERE n.nspname = 'public' AND con.conrelid <> '"__EFMigrationsHistory"'::regclass
                UNION ALL
                SELECT format('role %s %s %s', "Id", "Name", "NormalizedName") FROM "AspNetRoles"
            ) AS schema_items ORDER BY item COLLATE "C"
            """;
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(Query, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var items = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(reader.GetString(0));
        }

        return items;
    }
}
