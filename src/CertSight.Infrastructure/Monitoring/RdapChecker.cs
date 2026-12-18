using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using CertSight.Core.Monitoring;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Domain registration lookup through RDAP. The registry of the extension is found in the IANA bootstrap file (cached for a day);
/// <see cref="MonitoringOptions.RdapBaseUrl"/> is the fallback. Redirects are followed by the HTTP client (bounded).
/// With <see cref="AnalysisOptions.RegistrationWhois"/>, an extension absent from the bootstrap file is looked up in WHOIS.
/// </summary>
public sealed class RdapChecker(
    HttpClient httpClient, IOptions<MonitoringOptions> options, TimeProvider timeProvider, WhoisClient? whoisClient = null)
    : IDomainRegistrationChecker, IDisposable
{
    private static readonly TimeSpan _bootstrapLifetime = TimeSpan.FromDays(1);
    private static readonly TimeSpan _bootstrapRetry = TimeSpan.FromMinutes(15);

    // Several hostnames often share a registrable domain: one answer serves them all, and RDAP servers are rate limited.
    private static readonly TimeSpan _resultLifetime = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, (DateTimeOffset ExpiresAt, DomainRegistrationResult Result)> _results = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _bootstrapLock = new(1, 1);
    private Dictionary<string, string> _registries = [];
    private DateTimeOffset _bootstrapRefreshAt = DateTimeOffset.MinValue;

    public void Dispose() => _bootstrapLock.Dispose();

    public async Task<DomainRegistrationResult> CheckAsync(
        string registrableDomain, AnalysisOptions checkOptions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(registrableDomain);
        var whois = whoisClient is not null && checkOptions.HasFlag(AnalysisOptions.RegistrationWhois);
        var key = (whois ? "whois:" : "") + registrableDomain;
        if (_results.TryGetValue(key, out var cached) && cached.ExpiresAt > timeProvider.GetUtcNow())
        {
            return cached.Result;
        }

        var registries = await RegistriesAsync(cancellationToken);
        var extension = registrableDomain[(registrableDomain.LastIndexOf('.') + 1)..].ToLowerInvariant();
        DomainRegistrationResult result;
        if (whois && registries.Count > 0 && !registries.ContainsKey(extension))
        {
            // The extension has no RDAP registry: the fallback server would not know it either.
            result = await whoisClient!.CheckAsync(registrableDomain, cancellationToken);
        }
        else
        {
            result = await RdapAsync(registrableDomain, registries, cancellationToken);
            if (!result.Succeeded && whois && registries.Count == 0)
            {
                // Bootstrap file unavailable: the extension may have no RDAP registry at all.
                var fromWhois = await whoisClient!.CheckAsync(registrableDomain, cancellationToken);
                result = fromWhois.Succeeded ? fromWhois : result;
            }
        }

        if (result.Succeeded)
        {
            _results[key] = (timeProvider.GetUtcNow() + _resultLifetime, result);
        }

        return result;
    }

    private async Task<DomainRegistrationResult> RdapAsync(
        string registrableDomain, Dictionary<string, string> registries, CancellationToken cancellationToken)
    {
        var failure = "Aucun serveur RDAP n'a répondu.";
        foreach (var baseUrl in Servers(registrableDomain, registries))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.Value.CheckTimeout);
            var host = new Uri(baseUrl).Host;

            try
            {
                using var response = await httpClient.GetAsync(baseUrl.TrimEnd('/') + "/" + Uri.EscapeDataString(registrableDomain), timeout.Token);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return DomainRegistrationResult.Failure(
                        $"Le registre RDAP ({host}) ne connaît pas {registrableDomain} (extension non prise en charge ou domaine inexistant).");
                }

                if (!response.IsSuccessStatusCode)
                {
                    failure = response.StatusCode == HttpStatusCode.TooManyRequests
                        ? $"Limite de requêtes du serveur RDAP {host} atteinte : réessayer plus tard."
                        : $"Réponse inattendue du serveur RDAP {host} ({(int)response.StatusCode}).";
                    continue;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
                return Parse(document.RootElement);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                failure = ex switch
                {
                    OperationCanceledException => $"Délai dépassé en interrogeant le serveur RDAP {host}.",
                    JsonException => $"Réponse illisible du serveur RDAP {host}.",
                    _ => $"Serveur RDAP {host} injoignable : {ex.Message}",
                };
            }
        }

        return DomainRegistrationResult.Failure(failure);
    }

    private List<string> Servers(string registrableDomain, Dictionary<string, string> registries)
    {
        var servers = new List<string>();
        var extension = registrableDomain[(registrableDomain.LastIndexOf('.') + 1)..].ToLowerInvariant();
        if (registries.TryGetValue(extension, out var registry))
        {
            servers.Add(registry + "domain");
        }

        var fallback = options.Value.RdapBaseUrl;
        if (Uri.TryCreate(fallback, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && !servers.Contains(fallback.TrimEnd('/'), StringComparer.OrdinalIgnoreCase))
        {
            servers.Add(fallback.TrimEnd('/'));
        }

        return servers;
    }

    // Extension (without dot) to the base URL of its RDAP registry; empty when the bootstrap file cannot be read.
    private async Task<Dictionary<string, string>> RegistriesAsync(CancellationToken cancellationToken)
    {
        if (timeProvider.GetUtcNow() < _bootstrapRefreshAt)
        {
            return _registries;
        }

        await _bootstrapLock.WaitAsync(cancellationToken);
        try
        {
            if (timeProvider.GetUtcNow() < _bootstrapRefreshAt)
            {
                return _registries;
            }

            _bootstrapRefreshAt = timeProvider.GetUtcNow() + _bootstrapRetry;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.Value.CheckTimeout);
            try
            {
                await using var stream = await httpClient.GetStreamAsync(options.Value.RdapBootstrapUrl, timeout.Token);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
                _registries = ParseBootstrap(document.RootElement);
                _bootstrapRefreshAt = timeProvider.GetUtcNow() + _bootstrapLifetime;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                // Keep the previous map and use the fallback server until the next retry.
            }

            return _registries;
        }
        finally
        {
            _bootstrapLock.Release();
        }
    }

    internal static Dictionary<string, string> ParseBootstrap(JsonElement root)
    {
        var registries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!root.TryGetProperty("services", out var services) || services.ValueKind != JsonValueKind.Array)
        {
            return registries;
        }

        foreach (var service in services.EnumerateArray())
        {
            if (service.ValueKind != JsonValueKind.Array || service.GetArrayLength() < 2)
            {
                continue;
            }

            var url = service[1].EnumerateArray()
                .Select(u => u.GetString())
                .FirstOrDefault(u => u is not null && u.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
            if (url is null)
            {
                continue;
            }

            foreach (var extension in service[0].EnumerateArray())
            {
                if (extension.GetString() is { } name)
                {
                    registries[name] = url.EndsWith('/') ? url : url + "/";
                }
            }
        }

        return registries;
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

        var statuses = Strings(root, "status").Take(DomainRegistrationSnapshot.MaxStatuses).ToList();
        var nameServers = root.TryGetProperty("nameservers", out var servers) && servers.ValueKind == JsonValueKind.Array
            ? servers.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object).Select(s => Text(s, "ldhName")).OfType<string>().ToList()
            : [];

        // ICANN-accredited registries (gTLDs) apply the EPP transfer lock; ccTLDs often do not use it.
        var eppRegistry = Strings(root, "rdapConformance").Any(c => c.StartsWith("icann_rdap", StringComparison.OrdinalIgnoreCase));

        return new DomainRegistrationResult(
            true, null, FindRegistrar(root), registeredAt, expiresAt, statuses, nameServers, RegistrationSource.Rdap,
            DomainRegistrationAnalysis.TransferLocked(statuses, eppRegistry));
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

    private static IEnumerable<string> Strings(JsonElement element, string name) =>
        element.TryGetProperty(name, out var values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()!)
            : [];

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
