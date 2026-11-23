using System.Net;
using System.Text.Json;
using CertSight.Core.Monitoring;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>Domain registration lookup through RDAP. Redirects are followed by the HTTP client (HTTPS only, bounded).</summary>
public sealed class RdapChecker(HttpClient httpClient, IOptions<MonitoringOptions> options) : IDomainRegistrationChecker
{
    public async Task<DomainRegistrationResult> CheckAsync(string registrableDomain, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Value.CheckTimeout);

        try
        {
            var url = options.Value.RdapBaseUrl.TrimEnd('/') + "/" + Uri.EscapeDataString(registrableDomain);
            using var response = await httpClient.GetAsync(url, timeout.Token);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return DomainRegistrationResult.Failure("Aucun serveur RDAP ne publie ce nom de domaine (extension non prise en charge ou domaine inconnu).");
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return DomainRegistrationResult.Failure("Limite de requêtes du serveur RDAP atteinte : réessayer plus tard.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return DomainRegistrationResult.Failure($"Réponse RDAP inattendue ({(int)response.StatusCode}).");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
            return Parse(document.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return DomainRegistrationResult.Failure(ex is OperationCanceledException ? "Délai dépassé." : "Réponse RDAP inutilisable : " + ex.Message);
        }
    }

    internal static DomainRegistrationResult Parse(JsonElement root)
    {
        DateTimeOffset? registeredAt = null;
        DateTimeOffset? expiresAt = null;
        if (root.TryGetProperty("events", out var events) && events.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in events.EnumerateArray())
            {
                var action = Text(e, "eventAction");
                var date = e.TryGetProperty("eventDate", out var d) && d.ValueKind == JsonValueKind.String
                    && DateTimeOffset.TryParse(d.GetString(), out var parsed) ? parsed : (DateTimeOffset?)null;
                if (action == "registration")
                {
                    registeredAt ??= date;
                }
                else if (action == "expiration")
                {
                    expiresAt ??= date;
                }
            }
        }

        var statuses = root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.Array
            ? status.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()!).ToList()
            : [];

        return new DomainRegistrationResult(true, null, FindRegistrar(root), registeredAt, expiresAt, statuses);
    }

    private static string? FindRegistrar(JsonElement root)
    {
        if (!root.TryGetProperty("entities", out var entities) || entities.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var entity in entities.EnumerateArray())
        {
            if (!entity.TryGetProperty("roles", out var roles) || !roles.EnumerateArray().Any(r => r.GetString() == "registrar"))
            {
                continue;
            }

            if (entity.TryGetProperty("vcardArray", out var vcard) && vcard.GetArrayLength() > 1)
            {
                foreach (var property in vcard[1].EnumerateArray())
                {
                    if (property.GetArrayLength() > 3 && property[0].GetString() == "fn")
                    {
                        return property[3].GetString();
                    }
                }
            }

            return Text(entity, "handle");
        }

        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
