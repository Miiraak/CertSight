using System.Net;
using CertSight.Core.Monitoring;
using DnsClient;
using DnsClient.Protocol;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

public sealed class DnsChecker : IDnsChecker
{
    private static readonly QueryType[] _types = [QueryType.A, QueryType.AAAA, QueryType.CNAME, QueryType.MX, QueryType.NS];

    private readonly LookupClient _lookup;
    private readonly TimeSpan _timeout;

    public DnsChecker(IOptions<MonitoringOptions> options)
    {
        _timeout = options.Value.CheckTimeout;
        var servers = options.Value.DnsServers.Select(server =>
        {
            var endpoint = IPEndPoint.Parse(server);
            return endpoint.Port == 0 ? new IPEndPoint(endpoint.Address, 53) : endpoint;
        }).ToArray();
        var lookupOptions = servers.Length == 0 ? new LookupClientOptions() : new LookupClientOptions(servers);
        lookupOptions.Timeout = _timeout < TimeSpan.FromSeconds(5) ? _timeout : TimeSpan.FromSeconds(5);
        lookupOptions.Retries = 1;
        _lookup = new LookupClient(lookupOptions);
    }

    public async Task<DnsCheckResult> CheckAsync(string hostname, CancellationToken cancellationToken)
    {
        // One overall deadline: the record types are queried at the same time, not one after the other.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);

        var answers = await Task.WhenAll(_types.Select(type => QueryAsync(hostname, type, deadline.Token, cancellationToken)));
        var errors = answers.Where(a => a.Error is not null).Select(a => a.Error!).ToList();

        // Partial answers would look like deletions on the next check, so any error fails the whole check.
        return errors.Count > 0
            ? DnsCheckResult.Failure(
                "Réponse DNS incomplète. Vérifiez l'accès aux résolveurs depuis le Web et le Worker " +
                "ou configurez Monitoring:DnsServers. Détails : " + string.Join(" ; ", errors))
            : new DnsCheckResult(true, null, answers.SelectMany(a => a.Records).ToList());
    }

    private async Task<(IReadOnlyList<DnsRecord> Records, string? Error)> QueryAsync(string hostname, QueryType type, CancellationToken deadline, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _lookup.QueryAsync(hostname, type, cancellationToken: deadline);
            return response.HasError && response.Header.ResponseCode != DnsHeaderResponseCode.NotExistentDomain
                ? ([], $"{type}: {response.ErrorMessage}")
                : ([.. response.Answers.Select(Convert).OfType<DnsRecord>()], null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ([], $"{type}: délai dépassé.");
        }
        catch (Exception ex) when (ex is DnsResponseException or InvalidOperationException or ArgumentException or System.Net.Sockets.SocketException)
        {
            return ([], $"{type}: {ex.Message}");
        }
    }

    private static DnsRecord? Convert(DnsResourceRecord record) => record switch
    {
        ARecord a => new("A", a.Address.ToString()),
        AaaaRecord aaaa => new("AAAA", aaaa.Address.ToString()),
        CNameRecord c => new("CNAME", c.CanonicalName.Value),
        MxRecord mx => new("MX", $"{mx.Preference} {mx.Exchange.Value}"),
        NsRecord ns => new("NS", ns.NSDName.Value),
        _ => null,
    };
}
