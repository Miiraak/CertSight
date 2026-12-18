using System.Globalization;
using System.Net;

namespace CertSight.Core.Monitoring;

/// <summary>Rules applied to a DNS check (docs/architecture.md §6).</summary>
public static class DnsAnalysis
{
    public const int MaxSpfLookups = 10;
    public const int MinDkimKeyBits = 1024;

    // Domains used in CAA records and the organization names found in the certificates of each authority.
    private static readonly (string[] Domains, string[] Organizations)[] _authorities =
    [
        (["letsencrypt.org"], ["Let's Encrypt"]),
        (["digicert.com", "symantec.com", "geotrust.com", "thawte.com", "rapidssl.com", "digicert.ne.jp"], ["DigiCert"]),
        // ZeroSSL certificates are issued by Sectigo, which is the CAA value ZeroSSL asks for.
        (["sectigo.com", "comodoca.com", "comodo.com", "usertrust.com", "trust-provider.com"], ["Sectigo", "COMODO", "The USERTRUST Network", "ZeroSSL"]),
        (["globalsign.com"], ["GlobalSign"]),
        (["pki.goog", "google.com"], ["Google Trust Services"]),
        (["amazon.com", "amazontrust.com", "awstrust.com", "amazonaws.com"], ["Amazon"]),
        (["buypass.com", "buypass.no"], ["Buypass"]),
        (["ssl.com"], ["SSL Corporation"]),
        (["entrust.net", "affirmtrust.com"], ["Entrust", "AffirmTrust"]),
        (["godaddy.com", "starfieldtech.com"], ["GoDaddy", "Starfield"]),
        (["certum.pl", "certum.eu"], ["Asseco", "Unizeto", "Certum"]),
        (["swisssign.com"], ["SwissSign"]),
        (["harica.gr"], ["Hellenic Academic"]),
        (["actalis.it"], ["Actalis"]),
        (["microsoft.com"], ["Microsoft"]),
    ];

    private static readonly string[] _spfMechanisms = ["all", "include", "a", "mx", "ptr", "ip4", "ip6", "exists"];

    /// <summary>Problems in the e-mail security records. Empty when nothing is wrong or nothing was read.</summary>
    public static IReadOnlyList<string> MailIssues(MailSecurity? mail)
    {
        var issues = new List<string>();
        if (mail is null)
        {
            return issues;
        }

        switch (mail.SpfRecords.Length)
        {
            case 0 when mail.HasMx:
                issues.Add("aucun enregistrement SPF alors que le domaine reçoit du courrier");
                break;
            case > 1:
                issues.Add($"{mail.SpfRecords.Length} enregistrements SPF (un seul est permis)");
                break;
            case 1:
                issues.AddRange(SpfIssues(mail.SpfRecords[0], mail.SpfLookups));
                break;
        }

        if (mail.Dmarc is null)
        {
            if (mail.HasMx || mail.SpfRecords.Length > 0)
            {
                issues.Add("aucun enregistrement DMARC (_dmarc)");
            }
        }
        else if (Tags(mail.Dmarc, "v=DMARC1") is not { } dmarc || !dmarc.TryGetValue("p", out var policy)
            || policy is not ("none" or "quarantine" or "reject"))
        {
            issues.Add("enregistrement DMARC invalide");
        }
        else if (policy == "none")
        {
            issues.Add("politique DMARC p=none : les messages usurpés ne sont pas bloqués");
        }

        foreach (var key in mail.Dkim)
        {
            if (!key.Found)
            {
                issues.Add($"sélecteur DKIM « {key.Selector} » introuvable");
            }
            else if (key.Revoked)
            {
                issues.Add($"clé DKIM « {key.Selector} » révoquée (p= vide)");
            }
            else if (key.KeyBits is { } bits && bits < MinDkimKeyBits)
            {
                issues.Add($"clé DKIM « {key.Selector} » de {bits} bits");
            }
        }

        if (mail.MtaSts is not null && (Tags(mail.MtaSts, "v=STSv1") is not { } sts || !sts.ContainsKey("id")))
        {
            issues.Add("enregistrement MTA-STS (_mta-sts) invalide");
        }

        if (mail.TlsRpt is not null && (Tags(mail.TlsRpt, "v=TLSRPTv1") is not { } rpt || !rpt.ContainsKey("rua")))
        {
            issues.Add("enregistrement TLS-RPT (_smtp._tls) invalide");
        }

        return issues;
    }

    /// <summary>Syntax errors, a policy that allows everyone, and too many DNS lookups.</summary>
    public static IReadOnlyList<string> SpfIssues(string record, int? lookups)
    {
        ArgumentNullException.ThrowIfNull(record);
        var issues = new List<string>();
        var terms = record.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var invalid = terms.Skip(1).Where(term => !IsValidSpfTerm(term)).ToList();
        if (!terms[0].Equals("v=spf1", StringComparison.OrdinalIgnoreCase) || invalid.Count > 0)
        {
            issues.Add("syntaxe SPF invalide" + (invalid.Count > 0 ? $" ({string.Join(", ", invalid.Take(3))})" : ""));
        }

        if (terms.Any(term => term.Equals("all", StringComparison.OrdinalIgnoreCase) || term.Equals("+all", StringComparison.OrdinalIgnoreCase)))
        {
            issues.Add("SPF « +all » autorise n'importe quel serveur à envoyer pour le domaine");
        }

        if (lookups > MaxSpfLookups)
        {
            issues.Add($"SPF nécessite plus de {MaxSpfLookups} requêtes DNS ({lookups}) : l'évaluation échoue (permerror)");
        }

        return issues;
    }

    /// <summary>A CAA policy that does not allow the authority of the current certificate; <see langword="null"/> otherwise or when unknown.</summary>
    public static string? CaaMismatch(DnsRecordSnapshot? dns, SslCertificateSnapshot? ssl)
    {
        if (dns is not { Succeeded: true } || ssl is not { Succeeded: true, Issuer: { } issuer } || dns.FailedTypes.Contains("CAA"))
        {
            return null;
        }

        var caa = dns.Records.Where(r => r.StartsWith("CAA ", StringComparison.Ordinal))
            .Select(r => r[4..].Split(' ', 3))
            .Where(parts => parts.Length == 3)
            .Select(parts => (Tag: parts[1], Domain: parts[2].Split(';')[0].Trim().Trim('"')))
            .ToList();
        var wildcard = ssl.Subject?.StartsWith("CN=*.", StringComparison.Ordinal) == true && caa.Any(c => c.Tag == "issuewild");
        var allowed = caa.Where(c => c.Tag == (wildcard ? "issuewild" : "issue")).Select(c => c.Domain).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (allowed.Count == 0)
        {
            return null;
        }

        var organization = SslAnalysis.Authority(issuer);
        var authority = _authorities.FirstOrDefault(a => a.Organizations.Any(o => organization.Contains(o, StringComparison.OrdinalIgnoreCase)));
        if (authority.Domains is null || authority.Domains.Any(allowed.Contains))
        {
            return null;
        }

        var policy = string.Join(", ", allowed.Select(d => d.Length == 0 ? "aucune autorité" : d).Order(StringComparer.Ordinal));
        return $"La politique CAA ({policy}) n'autorise pas l'autorité du certificat actuel ({organization}) : son renouvellement sera refusé.";
    }

    /// <summary>Authoritative servers that fail or disagree on the zone serial.</summary>
    public static IReadOnlyList<string> DelegationIssues(DnsRecordSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var issues = snapshot.NameServers.Where(ns => ns.Error is not null).Select(ns => $"{ns.Name} : {ns.Error}").ToList();
        var serials = snapshot.NameServers.Where(ns => ns.Serial is not null).Select(ns => ns.Serial!.Value).Distinct().ToList();
        if (serials.Count > 1)
        {
            issues.Add("numéros de série SOA différents (" + string.Join(", ", serials.Order().Select(s => s.ToString(CultureInfo.InvariantCulture))) + ")");
        }

        return issues;
    }

    /// <summary>Tags of a <c>key=value;</c> record that starts with <paramref name="version"/>; <see langword="null"/> otherwise.</summary>
    private static Dictionary<string, string>? Tags(string record, string version)
    {
        var parts = record.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !parts[0].Replace(" ", "", StringComparison.Ordinal).Equals(version, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in parts.Skip(1))
        {
            var equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                return null;
            }

            tags[part[..equals].Trim()] = part[(equals + 1)..].Trim().ToLowerInvariant();
        }

        return tags;
    }

    private static bool IsValidSpfTerm(string term)
    {
        var body = term.TrimStart('+', '-', '~', '?');
        if (body.Length < term.Length - 1)
        {
            return false;
        }

        var equals = body.IndexOf('=', StringComparison.Ordinal);
        var colon = body.IndexOfAny([':', '/']);
        if (equals > 0 && (colon < 0 || equals < colon))
        {
            // Modifier (redirect=, exp= or an unknown one, which must be ignored).
            return body.Length == term.Length && equals < body.Length - 1;
        }

        var name = (colon < 0 ? body : body[..colon]).ToLowerInvariant();
        if (!_spfMechanisms.Contains(name))
        {
            return false;
        }

        var argument = colon < 0 ? null : body[(colon + 1)..];
        return name switch
        {
            "all" => argument is null,
            "include" or "exists" => !string.IsNullOrEmpty(argument) && body[colon] == ':',
            "ip4" => argument is not null && body[colon] == ':' && IsNetwork(argument, 32),
            "ip6" => argument is not null && body[colon] == ':' && IsNetwork(argument, 128),
            _ => true,
        };
    }

    private static bool IsNetwork(string value, int maxPrefix)
    {
        var slash = value.IndexOf('/', StringComparison.Ordinal);
        var address = slash < 0 ? value : value[..slash];
        return IPAddress.TryParse(address, out var ip)
            && (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) == (maxPrefix == 32)
            && (slash < 0 || (int.TryParse(value[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var prefix) && prefix <= maxPrefix));
    }
}
