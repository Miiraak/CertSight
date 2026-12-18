using System.Net;
using DnsClient;
using DnsClient.Protocol;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>Answer of one DNS query; <see cref="Code"/> is the response code, including NXDOMAIN and SERVFAIL.</summary>
internal sealed record DnsAnswer(DnsHeaderResponseCode Code, IReadOnlyList<DnsResourceRecord> Records, bool AuthenticData, bool Authoritative);

internal interface IDnsResolver
{
    /// <summary>Recursive query through the configured resolvers, with the DNSSEC OK bit.</summary>
    Task<DnsAnswer> QueryAsync(string name, QueryType type, CancellationToken cancellationToken);

    /// <summary>Non-recursive query sent to one server (authoritative checks). The address must have passed the SSRF guard.</summary>
    Task<DnsAnswer> QueryServerAsync(IPAddress server, string name, QueryType type, CancellationToken cancellationToken);
}

internal sealed class DnsClientResolver : IDnsResolver
{
    private readonly LookupClient _lookup;
    private readonly LookupClient _direct;

    public DnsClientResolver(IReadOnlyList<IPEndPoint> servers, TimeSpan timeout)
    {
        var lookupOptions = servers.Count == 0 ? new LookupClientOptions() : new LookupClientOptions([.. servers]);
        lookupOptions.Timeout = timeout;
        lookupOptions.Retries = 1;
        lookupOptions.RequestDnsSecRecords = true;
        _lookup = new LookupClient(lookupOptions);

        // Direct queries bypass the cache: an answer of the resolver must not stand for the authoritative server.
        _direct = new LookupClient(new LookupClientOptions
        {
            Timeout = timeout,
            Retries = 0,
            Recursion = false,
            UseCache = false,
            ContinueOnDnsError = false,
            ContinueOnEmptyResponse = false,
        });
    }

    public async Task<DnsAnswer> QueryAsync(string name, QueryType type, CancellationToken cancellationToken) =>
        ToAnswer(await _lookup.QueryAsync(name, type, cancellationToken: cancellationToken));

    public async Task<DnsAnswer> QueryServerAsync(IPAddress server, string name, QueryType type, CancellationToken cancellationToken) =>
        ToAnswer(await _direct.QueryServerAsync([new IPEndPoint(server, 53)], name, type, QueryClass.IN, cancellationToken));

    private static DnsAnswer ToAnswer(IDnsQueryResponse response) =>
        new(response.Header.ResponseCode, [.. response.Answers], response.Header.IsAuthenticData, response.Header.HasAuthorityAnswer);
}
