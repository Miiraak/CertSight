using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CertSight.Core.Monitoring;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// WHOIS lookup (RFC 3912, TCP port 43) for the extensions without an RDAP registry. The server of the extension is found
/// through <c>whois.iana.org</c> (cached for a day). Every connection goes through the anti-SSRF guard; the response is bounded.
/// </summary>
public sealed class WhoisClient
{
    internal const int MaxResponseBytes = 64 * 1024;

    private static readonly TimeSpan _referralLifetime = TimeSpan.FromDays(1);

    private readonly ServerNetworkPolicy _networkPolicy;
    private readonly TimeSpan _timeout;
    private readonly string _referralServer;
    private readonly int _port;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, (DateTimeOffset ExpiresAt, string? Server)> _servers = new(StringComparer.OrdinalIgnoreCase);

    public WhoisClient(ServerNetworkPolicy networkPolicy, IOptions<MonitoringOptions> options, TimeProvider timeProvider)
        : this(networkPolicy, (options ?? throw new ArgumentNullException(nameof(options))).Value.CheckTimeout, "whois.iana.org", 43, timeProvider)
    {
    }

    internal WhoisClient(ServerNetworkPolicy networkPolicy, TimeSpan timeout, string referralServer, int port, TimeProvider timeProvider)
    {
        _networkPolicy = networkPolicy;
        _timeout = timeout;
        _referralServer = referralServer;
        _port = port;
        _timeProvider = timeProvider;
    }

    public async Task<DomainRegistrationResult> CheckAsync(string registrableDomain, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(registrableDomain);
        var extension = registrableDomain[(registrableDomain.LastIndexOf('.') + 1)..].ToLowerInvariant();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        string? server = null;
        try
        {
            server = await ServerAsync(extension, timeout.Token);
            if (server is null)
            {
                return DomainRegistrationResult.Failure($"Aucun serveur RDAP ni WHOIS n'est publié pour l'extension .{extension}.");
            }

            return WhoisParser.Parse(await QueryAsync(server, registrableDomain, timeout.Token), registrableDomain, server);
        }
        catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException
            or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            var name = server ?? _referralServer;
            return DomainRegistrationResult.Failure(ex is OperationCanceledException
                ? $"Délai dépassé en interrogeant le serveur WHOIS {name}."
                : $"Serveur WHOIS {name} injoignable : {ex.Message}");
        }
    }

    private async Task<string?> ServerAsync(string extension, CancellationToken cancellationToken)
    {
        if (_servers.TryGetValue(extension, out var cached) && cached.ExpiresAt > _timeProvider.GetUtcNow())
        {
            return cached.Server;
        }

        var server = WhoisParser.ReferralServer(await QueryAsync(_referralServer, extension, cancellationToken));
        _servers[extension] = (_timeProvider.GetUtcNow() + _referralLifetime, server);
        return server;
    }

    private async Task<string> QueryAsync(string server, string query, CancellationToken cancellationToken)
    {
        var allowPrivate = await _networkPolicy.AllowsPrivateAddressesAsync(cancellationToken);
        var address = await NetworkGuard.ResolveAsync(server, allowPrivate, cancellationToken);
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(new IPEndPoint(address, _port), cancellationToken);
        await using var stream = new NetworkStream(socket, ownsSocket: false);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(query + "\r\n"), cancellationToken);

        var buffer = new byte[MaxResponseBytes];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
        {
            length += read;
        }

        return Encoding.UTF8.GetString(buffer, 0, length);
    }
}

/// <summary>Reads the common WHOIS formats ("key: value" lines and indented blocks). An unknown date stays <see langword="null"/>.</summary>
internal static class WhoisParser
{
    private static readonly string[] _registrarKeys = ["registrar", "registrar name", "sponsoring registrar"];

    private static readonly string[] _createdKeys =
    [
        "creation date", "created", "created on", "registered on", "registered", "registration date", "registration time",
        "domain registration date", "domain record activated", "first registration date",
    ];

    private static readonly string[] _expiresKeys =
    [
        "registry expiry date", "registrar registration expiration date", "expiration date", "expiry date", "expires", "expires on",
        "expire", "paid-till", "expiration time", "renewal date", "domain expiration date", "valid until",
    ];

    private static readonly string[] _nameServerKeys = ["name server", "name servers", "nameserver", "nameservers", "nserver"];

    private static readonly string[] _statusKeys = ["domain status", "status", "state"];

    private static readonly string[] _notFound = ["no match", "not found", "no entries found", "no data found", "domain not found", "no object found"];

    private static readonly string[] _timeZoneSuffixes = [" (UTC)", " UTC", " GMT"];

    private static readonly string[] _dateFormats =
    [
        "yyyy.MM.dd", "yyyy.MM.dd HH:mm:ss", "yyyy/MM/dd", "yyyy/MM/dd HH:mm:ss", "dd-MMM-yyyy", "dd.MM.yyyy", "dd.MM.yyyy HH:mm:ss",
        "yyyyMMdd",
    ];

    /// <returns>The WHOIS server named by IANA for an extension, or <see langword="null"/>.</returns>
    public static string? ReferralServer(string text)
    {
        var server = Fields(text).FirstOrDefault(f => f.Key == "whois").Value;
        return server is { Length: > 0 } && Uri.CheckHostName(server) is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6
            ? server.ToLowerInvariant()
            : null;
    }

    public static DomainRegistrationResult Parse(string text, string registrableDomain, string server)
    {
        var lines = text.Split('\n');
        if (lines.Select(l => l.Trim().TrimStart('%', '#', ' ').ToLowerInvariant()).Any(l => _notFound.Any(n => l.StartsWith(n, StringComparison.Ordinal))))
        {
            return DomainRegistrationResult.Failure($"Le serveur WHOIS {server} ne connaît pas {registrableDomain}.");
        }

        var fields = Fields(text);
        var registrar = First(fields, _registrarKeys);
        var registeredAt = Date(First(fields, _createdKeys));
        var expiresAt = Date(First(fields, _expiresKeys));
        var nameServers = fields.Where(f => _nameServerKeys.Contains(f.Key))
            .Select(f => f.Value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "")
            .Where(n => n.Contains('.', StringComparison.Ordinal) && Uri.CheckHostName(n.TrimEnd('.')) == UriHostNameType.Dns)
            .ToList();
        var statuses = fields.Where(f => _statusKeys.Contains(f.Key))
            .SelectMany(f => f.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(s => s.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(DomainRegistrationSnapshot.MaxStatuses)
            .ToList();

        if (registrar is null && registeredAt is null && expiresAt is null && nameServers.Count == 0 && statuses.Count == 0)
        {
            return DomainRegistrationResult.Failure($"Réponse du serveur WHOIS {server} non reconnue.");
        }

        return new DomainRegistrationResult(
            true, null, registrar, registeredAt, expiresAt, statuses, nameServers, RegistrationSource.Whois,
            DomainRegistrationAnalysis.TransferLocked(statuses, eppRegistry: false));
    }

    /// <summary>"key: value" lines; an empty value opens a block whose indented lines are values of the same key.</summary>
    internal static List<KeyValuePair<string, string>> Fields(string text)
    {
        var fields = new List<KeyValuePair<string, string>>();
        string? block = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] is '%' or '#' or '>')
            {
                block = null;
                continue;
            }

            var colon = trimmed.IndexOf(':', StringComparison.Ordinal);
            var key = colon > 0 ? trimmed[..colon].Trim().ToLowerInvariant() : null;
            if (key is not null && IsKey(key))
            {
                var value = trimmed[(colon + 1)..].Trim();
                if (value.Length == 0)
                {
                    block = key;
                }
                else
                {
                    block = null;
                    fields.Add(new(key, value));
                }
            }
            else if (block is not null && char.IsWhiteSpace(line[0]))
            {
                fields.Add(new(block, trimmed));
            }
        }

        return fields;
    }

    private static bool IsKey(string key) =>
        key.Length <= 40 && char.IsAsciiLetter(key[0]) && key.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_' or '/' or '(' or ')');

    private static string? First(List<KeyValuePair<string, string>> fields, string[] keys) =>
        fields.FirstOrDefault(f => keys.Contains(f.Key)).Value is { Length: > 0 } value ? value : null;

    internal static DateTimeOffset? Date(string? value)
    {
        if (value is null)
        {
            return null;
        }

        foreach (var suffix in _timeZoneSuffixes)
        {
            if (value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                value = value[..^suffix.Length].TrimEnd();
            }
        }

        var styles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
        if (DateTimeOffset.TryParseExact(value, _dateFormats, CultureInfo.InvariantCulture, styles, out var exact))
        {
            return exact;
        }

        // ISO 8601 only: other forms such as 01/02/2027 are ambiguous and are not guessed.
        return value.Length >= 10 && char.IsAsciiDigit(value[0]) && value[4] == '-' && value[7] == '-'
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, styles, out var iso)
            ? iso
            : null;
    }
}
