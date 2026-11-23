using CertSight.Core.Monitoring;
using DnsClient;
using DnsClient.Protocol;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

public sealed class DnsChecker(IOptions<MonitoringOptions> options) : IDnsChecker
{
    private static readonly QueryType[] _types = [QueryType.A, QueryType.AAAA, QueryType.CNAME, QueryType.MX, QueryType.NS];

    public async Task<DnsCheckResult> CheckAsync(string hostname, CancellationToken cancellationToken)
    {
        var lookup = new LookupClient(new LookupClientOptions { Timeout = options.Value.CheckTimeout, Retries = 1 });
        var records = new List<DnsRecord>();
        var errors = new List<string>();

        foreach (var type in _types)
        {
            try
            {
                var response = await lookup.QueryAsync(hostname, type, cancellationToken: cancellationToken);
                if (response.HasError && response.Header.ResponseCode != DnsHeaderResponseCode.NotExistentDomain)
                {
                    errors.Add($"{type}: {response.ErrorMessage}");
                    continue;
                }

                records.AddRange(response.Answers.Select(Convert).OfType<DnsRecord>());
            }
            catch (DnsResponseException ex)
            {
                errors.Add($"{type}: {ex.Message}");
            }
        }

        // Partial answers would look like deletions on the next check, so any error fails the whole check.
        return errors.Count > 0
            ? DnsCheckResult.Failure(string.Join(" ; ", errors))
            : new DnsCheckResult(true, null, records);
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
