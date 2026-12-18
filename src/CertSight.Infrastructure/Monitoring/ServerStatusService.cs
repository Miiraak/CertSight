using System.Diagnostics;
using System.Reflection;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Infrastructure.Monitoring;

public enum ModuleHealth
{
    Ok,
    Warning,
    Error,
}

public sealed record ModuleStatus(string Name, ModuleHealth Health, string Detail)
{
    /// <summary>Measured round trip, when the module answered.</summary>
    public TimeSpan? ResponseTime { get; init; }
}

public sealed record DataCount(string Label, long Value);

public sealed record ServiceSummary(WorkerStatus Worker, ModuleStatus Database, long WorkingSetBytes);

public sealed record ServerOverview(
    WorkerStatus Worker,
    ModuleStatus Database,
    long DatabaseSizeBytes,
    int PendingMigrations,
    IReadOnlyList<DataCount> Counts,
    long PendingChecks,
    string WebVersion,
    DateTimeOffset WebStartedAt);

/// <summary>
/// Health of the server modules, for the server administration page. Counts span every MSP account (they are installation figures, no tenant
/// data), hence the plain SQL: tenant query filters would hide them. Callers must be restricted to server administrators.
/// </summary>
public sealed class ServerStatusService(
    CertSightDbContext dbContext,
    WorkerHeartbeatService heartbeat,
    ISslCertificateChecker sslChecker,
    IDnsChecker dnsChecker,
    IDomainRegistrationChecker registrationChecker)
{
    /// <summary>Public host used to test the outgoing DNS, TLS and RDAP paths.</summary>
    public const string ProbeDomain = "iana.org";

    private static readonly TimeSpan _probeTimeout = TimeSpan.FromSeconds(20);

    public static string ApplicationVersion { get; } =
        (Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev").Split('+')[0];

    public async Task<ServiceSummary> GetSummaryAsync(CancellationToken cancellationToken)
    {
        var worker = await heartbeat.GetStatusAsync(cancellationToken);
        var database = await CheckDatabaseAsync(cancellationToken);
        using var process = Process.GetCurrentProcess();
        return new(worker, database, process.WorkingSet64);
    }

    public async Task<ServerOverview> GetOverviewAsync(CancellationToken cancellationToken)
    {
        var worker = await heartbeat.GetStatusAsync(cancellationToken);
        var database = await CheckDatabaseAsync(cancellationToken);

        var pendingMigrations = 0;
        long size = 0;
        long pendingChecks = 0;
        List<DataCount> counts = [];
        if (database.Health != ModuleHealth.Error)
        {
            pendingMigrations = (await dbContext.Database.GetPendingMigrationsAsync(cancellationToken)).Count();
            size = await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT pg_database_size(current_database()) AS \"Value\""), cancellationToken);
            pendingChecks = await ScalarAsync(
                dbContext.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"MonitoredDomains\" WHERE \"CheckRequestedAt\" IS NOT NULL"), cancellationToken);
            counts =
            [
                new("Comptes MSP", await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"MspAccounts\""), cancellationToken)),
                new("Utilisateurs", await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"AspNetUsers\""), cancellationToken)),
                new("Organisations", await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"Organizations\""), cancellationToken)),
                new("Domaines surveillés", await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"MonitoredDomains\""), cancellationToken)),
                new("Contrôles SSL enregistrés", await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"SslCertificateSnapshots\""), cancellationToken)),
                new("Contrôles DNS enregistrés", await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"DnsRecordSnapshots\""), cancellationToken)),
                new("Contrôles de nom de domaine enregistrés", await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"DomainRegistrationSnapshots\""), cancellationToken)),
                new("Contrôles de site web enregistrés", await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"HttpCheckSnapshots\""), cancellationToken)),
                new("Alertes", await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"Alerts\""), cancellationToken)),
            ];
        }

        using var process = Process.GetCurrentProcess();
        return new ServerOverview(
            worker, database, size, pendingMigrations, counts, pendingChecks, ApplicationVersion, new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero));
    }

    /// <summary>Exercises the paths the Worker depends on: database, DNS resolver, outgoing TLS connection and RDAP.</summary>
    public async Task<IReadOnlyList<ModuleStatus>> RunDiagnosticsAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_probeTimeout);

        var database = CheckDatabaseAsync(timeout.Token);
        var dns = ProbeAsync("Résolveur DNS", async token =>
        {
            var result = await dnsChecker.CheckAsync(ProbeDomain, ProbeDomain, DnsCheckOptions.Default, token);
            return (result.Succeeded, result.Succeeded ? $"{result.Records.Count} enregistrement(s) obtenu(s) pour {ProbeDomain}." : result.Error);
        });
        var tls = ProbeAsync("Connexions TLS sortantes (SSL/TLS)", async token =>
        {
            var result = await sslChecker.CheckAsync(ProbeDomain, 443, SslCheckOptions.Default, token);
            return (result.Succeeded, result.Succeeded ? $"Certificat de {ProbeDomain} lu (expire le {result.NotAfter:dd.MM.yyyy})." : result.Error);
        });
        var rdap = ProbeAsync("Registre RDAP (noms de domaine)", async token =>
        {
            var result = await registrationChecker.CheckAsync(ProbeDomain, AnalysisOptions.None, token);
            return (result.Succeeded, result.Succeeded ? $"Réponse du registre pour {ProbeDomain}." : result.Error);
        });

        return await Task.WhenAll(database, dns, tls, rdap);

        async Task<ModuleStatus> ProbeAsync(string name, Func<CancellationToken, Task<(bool Succeeded, string? Detail)>> probe)
        {
            try
            {
                var (succeeded, detail) = await probe(timeout.Token);
                return new(name, succeeded ? ModuleHealth.Ok : ModuleHealth.Error, detail ?? "Aucune réponse.");
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                return new(name, ModuleHealth.Error, ex is OperationCanceledException ? "Délai dépassé." : ex.Message);
            }
        }
    }

    private async Task<ModuleStatus> CheckDatabaseAsync(CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            await ScalarAsync(dbContext.Database.SqlQuery<long>($"SELECT 1 AS \"Value\""), cancellationToken);
            watch.Stop();
            var detail = $"PostgreSQL répond en {watch.ElapsedMilliseconds} ms.";
            var status = watch.ElapsedMilliseconds > 500
                ? new ModuleStatus("Base de données", ModuleHealth.Warning, detail + " Temps de réponse élevé.")
                : new ModuleStatus("Base de données", ModuleHealth.Ok, detail);
            return status with { ResponseTime = watch.Elapsed };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new("Base de données", ModuleHealth.Error, ex.Message);
        }
    }

    private static async Task<long> ScalarAsync(IQueryable<long> query, CancellationToken cancellationToken) =>
        await query.SingleAsync(cancellationToken);
}
