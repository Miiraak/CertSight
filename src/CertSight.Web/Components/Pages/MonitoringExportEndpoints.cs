using System.Globalization;
using System.Text;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Tenancy;
using CertSight.Web.Components.Pages.Domains;

namespace CertSight.Web.Components.Pages;

internal static class MonitoringExportEndpoints
{
    public static void MapMonitoringExports(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/domains/export.csv", ExportDomainsAsync).RequireAuthorization();
        endpoints.MapGet("/alerts/export.csv", ExportAlertsAsync).RequireAuthorization();
    }

    private static async Task<IResult> ExportDomainsAsync(
        Guid? organizationId, OrganizationService organizations, MonitoringQueryService monitoring,
        TimeProvider timeProvider, HttpContext context, CancellationToken cancellationToken)
    {
        if (organizationId is { } id && await organizations.FindAsync(id, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = "no-store";
        var now = timeProvider.GetUtcNow();
        return Results.Stream(async stream =>
        {
            await using var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true);
            await WriteRowAsync(writer, cancellationToken,
                "Organisation", "Nom d'hôte", "Port", "Surveillance", "Certificat", "Échéance SSL (UTC)",
                "Échéance du domaine (UTC)", "Dernière erreur (SSL, DNS, RDAP)");
            await foreach (var row in monitoring.ExportDomainsAsync(organizationId).WithCancellation(cancellationToken))
            {
                var error = new[]
                {
                    (Message: row.Ssl?.Error, At: row.Ssl?.CheckedAt),
                    (Message: row.DnsError, At: row.DnsCheckedAt),
                    (Message: row.Registration?.Error, At: row.Registration?.CheckedAt),
                }.MaxBy(check => check.Message is null ? null : check.At).Message;
                await WriteRowAsync(writer, cancellationToken, row.OrganizationName, row.Hostname,
                    row.Port.ToString(CultureInfo.InvariantCulture), row.IsEnabled ? "Active" : "Suspendue",
                    SslStatusBadge.Label(SslStatusEvaluator.Evaluate(row.Ssl, now)), DateOf(row.Ssl?.NotAfter),
                    DateOf(row.Registration?.ExpiresAt), error);
            }
        }, "text/csv; charset=utf-8", "certsight-domaines.csv");
    }

    private static async Task<IResult> ExportAlertsAsync(
        Guid? organizationId, OrganizationService organizations, AlertService alerts, HttpContext context, CancellationToken cancellationToken)
    {
        if (organizationId is { } id && await organizations.FindAsync(id, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = "no-store";
        return Results.Stream(async stream =>
        {
            await using var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true);
            await WriteRowAsync(writer, cancellationToken, "Organisation", "Nom d'hôte", "Gravité", "État", "Problème",
                "Détection (UTC)", "Dernière observation (UTC)", "Résolution (UTC)");
            await foreach (var alert in alerts.ExportAsync(organizationId).WithCancellation(cancellationToken))
            {
                var severity = alert.Severity switch
                {
                    AlertSeverity.Critical => "Critique",
                    AlertSeverity.Warning => "Avertissement",
                    _ => "Information",
                };
                var state = alert.State switch
                {
                    AlertState.Acknowledged => "Prise en charge",
                    AlertState.Resolved => "Résolue",
                    _ => "Ouverte",
                };
                await WriteRowAsync(writer, cancellationToken, alert.OrganizationName, alert.Hostname, severity,
                    state, alert.Message, DateOf(alert.FirstSeenAt), DateOf(alert.LastSeenAt), DateOf(alert.ResolvedAt));
            }
        }, "text/csv; charset=utf-8", "certsight-alertes.csv");
    }

    private static string? DateOf(DateTimeOffset? date) => date?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static Task WriteRowAsync(StreamWriter writer, CancellationToken cancellationToken, params string?[] values) =>
        writer.WriteLineAsync(string.Join(';', values.Select(Escape)).AsMemory(), cancellationToken);

    private static string Escape(string? value)
    {
        value ??= "";
        var trimmed = value.AsSpan().TrimStart();
        if ((!trimmed.IsEmpty && trimmed[0] is '=' or '+' or '-' or '@') || (value.Length > 0 && value[0] is '\t' or '\r' or '\n'))
        {
            value = "'" + value;
        }

        return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }
}
