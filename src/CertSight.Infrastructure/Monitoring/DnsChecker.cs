using System.Net;
using System.Security.Cryptography;
using CertSight.Core.Monitoring;
using DnsClient;
using DnsClient.Protocol;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Reads the records of a host and the zone data of its registrable domain (docs/architecture.md §6). Every type is read
/// separately: a failed type is reported in <see cref="DnsCheckResult.FailedTypes"/> instead of failing the whole check.
/// Queries go to the configured resolvers; only <see cref="AnalysisOptions.DnsAuthoritative"/> contacts other servers,
/// after the SSRF guard has accepted their addresses (docs/security.md §3.3).
/// </summary>
public sealed class DnsChecker : IDnsChecker
{
    public const int MaxRecordsPerType = 50;
    public const int MaxTextLength = 1000;
    public const int MaxNameServers = 4;

    private static readonly QueryType[] _hostTypes = [QueryType.A, QueryType.AAAA, QueryType.CNAME, QueryType.MX, QueryType.NS, QueryType.TXT];

    private readonly IDnsResolver _resolver;
    private readonly ServerNetworkPolicy _networkPolicy;
    private readonly TimeSpan _timeout;

    public DnsChecker(IOptions<MonitoringOptions> options, ServerNetworkPolicy networkPolicy)
        : this(CreateResolver(options.Value), networkPolicy, options.Value.CheckTimeout)
    {
    }

    internal DnsChecker(IDnsResolver resolver, ServerNetworkPolicy networkPolicy, TimeSpan timeout)
    {
        _resolver = resolver;
        _networkPolicy = networkPolicy;
        _timeout = timeout;
    }

    public async Task<DnsCheckResult> CheckAsync(string hostname, string registrableDomain, DnsCheckOptions checkOptions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkOptions);

        // One overall deadline: the queries run at the same time, not one after the other.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        var context = new Context(_resolver, deadline.Token, cancellationToken);

        var host = Task.WhenAll(_hostTypes.Select(type => context.QueryAsync(hostname, type)));
        var caa = ReadCaaAsync(context, hostname, registrableDomain);
        var zone = ReadZoneAsync(context, registrableDomain);
        var mail = ReadMailAsync(context, registrableDomain, checkOptions.DkimSelectors ?? []);
        var nameServers = checkOptions.Analyses.HasFlag(AnalysisOptions.DnsAuthoritative)
            ? ReadNameServersAsync(context, registrableDomain)
            : Task.FromResult<IReadOnlyList<NameServerResult>>([]);
        await Task.WhenAll(host, caa, zone, mail, nameServers);

        var answers = await host;
        var errors = answers.Where(a => a.Error is not null).Select(a => a.Error!).Concat(context.Errors).ToList();
        if (answers.All(a => a.Error is not null))
        {
            return DnsCheckResult.Failure(
                "Réponse DNS impossible. Vérifiez l'accès aux résolveurs depuis le Web et le Worker " +
                "ou configurez Monitoring:DnsServers. Détails : " + string.Join(" ; ", errors));
        }

        var (caaRecords, caaFailed) = await caa;
        var (zoneRecords, serial, dnssec, zoneFailed) = await zone;
        var mailSecurity = await mail;
        var failed = _hostTypes.Zip(answers).Where(x => x.Second.Error is not null).Select(x => x.First.ToString()).ToList();
        failed.AddRange(caaFailed ? ["CAA"] : []);
        failed.AddRange(zoneFailed);
        failed.AddRange(mailSecurity is null ? ["MAIL"] : []);

        return new DnsCheckResult(
            true,
            errors.Count == 0 ? null : "Réponse DNS partielle : " + string.Join(" ; ", errors),
            [.. answers.SelectMany(a => a.Records), .. caaRecords, .. zoneRecords])
        {
            FailedTypes = failed,
            SoaSerial = serial,
            DanglingCnameTarget = answers[0].DanglingTarget,
            Dnssec = dnssec,
            Mail = mailSecurity,
            NameServers = await nameServers,
        };
    }

    /// <summary>CAA records that apply to the host: the closest name, up to the registrable domain, that has any (RFC 8659 §3).</summary>
    private static async Task<(IReadOnlyList<DnsRecord> Records, bool Failed)> ReadCaaAsync(Context context, string hostname, string registrableDomain)
    {
        for (var name = hostname; ; name = name[(name.IndexOf('.', StringComparison.Ordinal) + 1)..])
        {
            var answer = await context.QueryAsync(name, QueryType.CAA);
            if (answer.Error is not null)
            {
                return ([], true);
            }

            if (answer.Records.Count > 0 || name.Length <= registrableDomain.Length || !name.Contains('.', StringComparison.Ordinal))
            {
                return (answer.Records, false);
            }
        }
    }

    private static async Task<(IReadOnlyList<DnsRecord> Records, long? Serial, DnssecStatus Dnssec, IReadOnlyList<string> Failed)> ReadZoneAsync(
        Context context, string zone)
    {
        var soaTask = context.QueryAsync(zone, QueryType.SOA);
        var dsTask = context.QueryAsync(zone, QueryType.DS);
        var soa = await soaTask;
        var ds = await dsTask;
        var failed = new List<string>();
        var records = new List<DnsRecord>();
        long? serial = null;
        if (soa.Error is null)
        {
            var record = soa.Answer!.Records.OfType<SoaRecord>().FirstOrDefault();
            serial = record?.Serial;
            records.AddRange(soa.Records);
        }
        else
        {
            failed.Add("SOA");
        }

        if (ds.Error is null)
        {
            records.AddRange(ds.Records);
        }
        else
        {
            failed.Add("DS");
        }

        var dnssec = ds.Error is not null ? DnssecStatus.Unknown
            : ds.Records.Count == 0 ? DnssecStatus.NotSigned
            : soa.Answer?.Code == DnsHeaderResponseCode.ServerFailure ? DnssecStatus.Broken
            : soa.Error is not null ? DnssecStatus.Unknown
            : soa.Answer!.AuthenticData ? DnssecStatus.Valid
            : DnssecStatus.Unverified;
        return (records, serial, dnssec, failed);
    }

    private static async Task<MailSecurity?> ReadMailAsync(Context context, string domain, IReadOnlyList<string> selectors)
    {
        var mx = context.QueryAsync(domain, QueryType.MX);
        var txt = context.TextAsync(domain);
        var dmarc = context.TextAsync("_dmarc." + domain);
        var mtaSts = context.TextAsync("_mta-sts." + domain);
        var tlsRpt = context.TextAsync("_smtp._tls." + domain);
        var dkim = Task.WhenAll(selectors.Take(MonitoredDomain.MaxDkimSelectors).Select(s => ReadDkimAsync(context, s, domain)));
        await Task.WhenAll(mx, txt, dmarc, mtaSts, tlsRpt, dkim);
        if ((await mx).Error is not null || await txt is null || await dmarc is null || await mtaSts is null || await tlsRpt is null
            || (await dkim).Any(key => key is null))
        {
            return null;
        }

        var spf = (await txt)!.Where(t => IsVersion(t, "v=spf1")).ToList();
        int? lookups = spf.Count == 1 ? await CountSpfLookupsAsync(context, spf[0]) : null;
        var hasMx = (await mx).Answer!.Records.OfType<MxRecord>().Any(r => r.Exchange.Value.TrimEnd('.').Length > 0);
        return new MailSecurity(
            hasMx, spf, lookups,
            (await dmarc)!.FirstOrDefault(t => IsVersion(t, "v=DMARC1")),
            (await mtaSts)!.FirstOrDefault(t => IsVersion(t, "v=STSv1")),
            (await tlsRpt)!.FirstOrDefault(t => IsVersion(t, "v=TLSRPTv1")),
            [.. (await dkim)!.OfType<DkimKey>()]);
    }

    private static async Task<DkimKey?> ReadDkimAsync(Context context, string selector, string domain)
    {
        var texts = await context.TextAsync($"{selector}._domainkey.{domain}");
        if (texts is null)
        {
            return null;
        }

        var record = texts.FirstOrDefault(t => t.Contains("p=", StringComparison.Ordinal));
        if (record is null)
        {
            return new DkimKey(selector, false, false, null);
        }

        var tags = record.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(tag => tag.Split('=', 2))
            .Where(tag => tag.Length == 2)
            .GroupBy(tag => tag[0].Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First()[1].Replace(" ", "", StringComparison.Ordinal), StringComparer.OrdinalIgnoreCase);
        var key = tags.GetValueOrDefault("p") ?? "";
        if (key.Length == 0)
        {
            return new DkimKey(selector, true, true, null);
        }

        int? bits = null;
        if (!tags.TryGetValue("k", out var type) || type.Equals("rsa", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
                bits = rsa.KeySize;
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException)
            {
                bits = null;
            }
        }

        return new DkimKey(selector, true, false, bits);
    }

    /// <summary>Counts the mechanisms that need a DNS lookup (RFC 7208 §4.6.4), following include and redirect; stops above the limit.</summary>
    private static async Task<int?> CountSpfLookupsAsync(Context context, string record)
    {
        var count = 0;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>([record]);
        while (pending.TryDequeue(out var current) && count <= DnsAnalysis.MaxSpfLookups)
        {
            foreach (var term in current.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1))
            {
                var body = term.TrimStart('+', '-', '~', '?').ToLowerInvariant();
                string? target = body.StartsWith("include:", StringComparison.Ordinal) ? body[8..]
                    : body.StartsWith("redirect=", StringComparison.Ordinal) ? body[9..]
                    : null;
                if (target is null)
                {
                    count += body is "a" or "mx" or "ptr" || body.StartsWith("a:", StringComparison.Ordinal) || body.StartsWith("a/", StringComparison.Ordinal)
                        || body.StartsWith("mx:", StringComparison.Ordinal) || body.StartsWith("mx/", StringComparison.Ordinal)
                        || body.StartsWith("ptr:", StringComparison.Ordinal) || body.StartsWith("exists:", StringComparison.Ordinal) ? 1 : 0;
                    continue;
                }

                count++;
                if (count > DnsAnalysis.MaxSpfLookups || !visited.Add(target))
                {
                    continue;
                }

                var texts = await context.TextAsync(target);
                if (texts is null)
                {
                    return null;
                }

                foreach (var spf in texts.Where(t => IsVersion(t, "v=spf1")).Take(1))
                {
                    pending.Enqueue(spf);
                }
            }
        }

        return count;
    }

    /// <summary>SOA serial seen by each authoritative server, queried directly on an address accepted by the guard.</summary>
    private async Task<IReadOnlyList<NameServerResult>> ReadNameServersAsync(Context context, string zone)
    {
        var ns = await context.QueryAsync(zone, QueryType.NS, record: false);
        if (ns.Error is not null)
        {
            return [new NameServerResult(zone, null, null, ns.Error)];
        }

        var allowPrivate = await _networkPolicy.AllowsPrivateAddressesAsync(context.Deadline);
        var names = ns.Answer!.Records.OfType<NsRecord>().Select(r => r.NSDName.Value.TrimEnd('.').ToLowerInvariant())
            .Distinct().Order(StringComparer.Ordinal).Take(MaxNameServers);
        return await Task.WhenAll(names.Select(async name =>
        {
            var address = await context.QueryAsync(name, QueryType.A, record: false);
            var ip = address.Answer?.Records.OfType<ARecord>().Select(r => r.Address).FirstOrDefault();
            if (ip is null)
            {
                return new NameServerResult(name, null, null, address.Error ?? "adresse introuvable");
            }

            if (!allowPrivate && !NetworkGuard.IsPublic(ip))
            {
                return new NameServerResult(name, ip.ToString(), null, "adresse privée ou réservée : contrôle refusé");
            }

            var soa = await context.QueryServerAsync(ip, zone);
            return soa.Error is not null ? new NameServerResult(name, ip.ToString(), null, soa.Error)
                : !soa.Answer!.Authoritative || soa.Answer.Records.OfType<SoaRecord>().FirstOrDefault() is not { } record
                    ? new NameServerResult(name, ip.ToString(), null, "réponse non autoritaire (délégation défaillante)")
                    : new NameServerResult(name, ip.ToString(), record.Serial, null);
        }));
    }

    private static bool IsVersion(string text, string version) =>
        text.StartsWith(version, StringComparison.OrdinalIgnoreCase) && (text.Length == version.Length || text[version.Length] is ' ' or ';');

    private static DnsClientResolver CreateResolver(MonitoringOptions options)
    {
        var servers = options.DnsServers.Select(server =>
        {
            var endpoint = IPEndPoint.Parse(server);
            return endpoint.Port == 0 ? new IPEndPoint(endpoint.Address, 53) : endpoint;
        }).ToArray();
        return new DnsClientResolver(servers, options.CheckTimeout < TimeSpan.FromSeconds(5) ? options.CheckTimeout : TimeSpan.FromSeconds(5));
    }

    private sealed record Query(DnsAnswer? Answer, IReadOnlyList<DnsRecord> Records, string? Error, string? DanglingTarget = null);

    /// <summary>Queries of one check, sharing its deadline and collecting the errors of optional reads.</summary>
    private sealed class Context(IDnsResolver resolver, CancellationToken deadline, CancellationToken cancellationToken)
    {
        private readonly List<string> _errors = [];

        public CancellationToken Deadline => deadline;

        public IReadOnlyList<string> Errors
        {
            get
            {
                lock (_errors)
                {
                    return [.. _errors];
                }
            }
        }

        public async Task<Query> QueryAsync(string name, QueryType type, bool record = true)
        {
            var result = await RunAsync(name, type, () => resolver.QueryAsync(name, type, deadline));
            if (result.Error is not null && record && type is not (QueryType.A or QueryType.AAAA or QueryType.CNAME or QueryType.MX or QueryType.NS or QueryType.TXT))
            {
                AddError(result.Error);
            }

            return result;
        }

        public Task<Query> QueryServerAsync(IPAddress server, string zone) =>
            RunAsync(zone, QueryType.SOA, () => resolver.QueryServerAsync(server, zone, QueryType.SOA, deadline));

        /// <summary>Texts of the TXT records of a name; <see langword="null"/> if the query failed.</summary>
        public async Task<IReadOnlyList<string>?> TextAsync(string name)
        {
            var result = await RunAsync(name, QueryType.TXT, () => resolver.QueryAsync(name, QueryType.TXT, deadline));
            if (result.Error is not null)
            {
                AddError(result.Error);
                return null;
            }

            return [.. result.Answer!.Records.OfType<TxtRecord>().Take(MaxRecordsPerType).Select(Text)];
        }

        private async Task<Query> RunAsync(string name, QueryType type, Func<Task<DnsAnswer>> query)
        {
            try
            {
                var answer = await query();
                if (answer.Code is not (DnsHeaderResponseCode.NoError or DnsHeaderResponseCode.NotExistentDomain))
                {
                    return new Query(answer, [], $"{type} {name}: {answer.Code}");
                }

                var records = answer.Records.Select(ToRecord).OfType<DnsRecord>()
                    .Where(r => r.Type == type.ToString()).Take(MaxRecordsPerType).ToList();
                var dangling = type == QueryType.A && answer.Code == DnsHeaderResponseCode.NotExistentDomain
                    ? answer.Records.OfType<CNameRecord>().LastOrDefault()?.CanonicalName.Value.TrimEnd('.')
                    : null;
                return new Query(answer, records, null, dangling);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new Query(null, [], $"{type} {name}: délai dépassé.");
            }
            catch (Exception ex) when (ex is DnsResponseException or InvalidOperationException or ArgumentException or System.Net.Sockets.SocketException)
            {
                return new Query(null, [], $"{type} {name}: {ex.Message}");
            }
        }

        private void AddError(string error)
        {
            lock (_errors)
            {
                _errors.Add(error);
            }
        }
    }

    private static string Text(TxtRecord record)
    {
        var text = string.Concat(record.Text);
        return text.Length > MaxTextLength ? text[..MaxTextLength] : text;
    }

    private static DnsRecord? ToRecord(DnsResourceRecord record) => record switch
    {
        ARecord a => new("A", a.Address.ToString()),
        AaaaRecord aaaa => new("AAAA", aaaa.Address.ToString()),
        CNameRecord c => new("CNAME", c.CanonicalName.Value),
        MxRecord mx => new("MX", $"{mx.Preference} {mx.Exchange.Value}"),
        NsRecord ns => new("NS", ns.NSDName.Value),
        TxtRecord txt => new("TXT", Text(txt)),
        CaaRecord caa => new("CAA", $"{caa.Flags} {caa.Tag} {caa.Value}"),
        SoaRecord soa => new("SOA", $"{soa.MName.Value} {soa.RName.Value}"),
        DsRecord ds => new("DS", $"{ds.KeyTag} {ds.Algorithm} {ds.DigestType} {ds.DigestAsString}"),
        _ => null,
    };
}
