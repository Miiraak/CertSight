namespace CertSight.Core.Monitoring;

/// <summary>Points lost by a domain for one finding.</summary>
public sealed record GradeDeduction(int Points, string Reason);

/// <summary>Overall grade of a domain: A (best) to F, from a score out of 100 and the points lost.</summary>
public sealed record DomainGrade(char Letter, int Score, IReadOnlyList<GradeDeduction> Deductions);

/// <summary>
/// Grades a domain from its latest results (SSL/TLS, DNS, registration, website). A blocking problem (expired certificate or domain,
/// critical registry status, dangling CNAME) gives F whatever the score.
/// </summary>
public static class DomainGrader
{
    /// <summary>Website results older than this are ignored: the check may have been disabled since.</summary>
    public static readonly TimeSpan HttpResultLifetime = TimeSpan.FromDays(7);

    public static IReadOnlyList<char> Letters { get; } = ['A', 'B', 'C', 'D', 'E', 'F'];

    /// <returns><see langword="null"/> when the domain has no result yet.</returns>
    public static DomainGrade? Grade(
        SslCertificateSnapshot? ssl, DnsRecordSnapshot? dns, DomainRegistrationSnapshot? registration, HttpCheckSnapshot? http,
        DateTimeOffset now)
    {
        if (http is not null && now - http.CheckedAt > HttpResultLifetime)
        {
            http = null;
        }

        if (ssl is null && dns is null && registration is null && http is null)
        {
            return null;
        }

        var deductions = new List<GradeDeduction>();
        var blocking = false;
        if (ssl is not null)
        {
            blocking |= GradeSsl(deductions, ssl, now);
        }

        if (dns is not null)
        {
            blocking |= GradeDns(deductions, dns, ssl);
        }

        if (registration is { Succeeded: true })
        {
            blocking |= GradeRegistration(deductions, registration, now);
        }

        if (http is not null)
        {
            GradeHttp(deductions, http);
        }

        var score = Math.Max(0, 100 - deductions.Sum(d => d.Points));
        var letter = blocking ? 'F'
            : score >= 90 ? 'A'
            : score >= 80 ? 'B'
            : score >= 70 ? 'C'
            : score >= 60 ? 'D'
            : score >= 50 ? 'E'
            : 'F';
        return new DomainGrade(letter, score, deductions);
    }

    private static bool GradeSsl(List<GradeDeduction> deductions, SslCertificateSnapshot ssl, DateTimeOffset now)
    {
        switch (SslStatusEvaluator.Evaluate(ssl, now))
        {
            case SslStatus.Unreachable:
                deductions.Add(new(40, "Certificat injoignable"));
                return false;
            case SslStatus.Expired:
                deductions.Add(new(60, "Certificat expiré"));
                return true;
            case SslStatus.Invalid:
                deductions.Add(new(50, "Certificat invalide"));
                break;
            case SslStatus.Critical:
                deductions.Add(new(30, "Certificat expirant sous 7 jours"));
                break;
            case SslStatus.Warning:
                deductions.Add(new(15, "Certificat expirant sous 14 jours"));
                break;
            case SslStatus.Notice:
                deductions.Add(new(5, "Certificat expirant sous 30 jours"));
                break;
        }

        AddCapped(deductions, SslAnalysis.Weaknesses(ssl), 10, 30, "Configuration TLS : ");
        if (SslAnalysis.IntermediateExpiringFirst(ssl) is not null)
        {
            deductions.Add(new(10, "Intermédiaire expirant avant le certificat"));
        }

        if (SslAnalysis.InconsistentEndpoints(ssl).Count > 0)
        {
            deductions.Add(new(10, "Adresses présentant des certificats différents"));
        }

        return false;
    }

    private static bool GradeDns(List<GradeDeduction> deductions, DnsRecordSnapshot dns, SslCertificateSnapshot? ssl)
    {
        if (!dns.Succeeded)
        {
            deductions.Add(new(20, "DNS illisible"));
            return false;
        }

        var blocking = false;
        if (dns.DanglingCnameTarget is not null)
        {
            deductions.Add(new(40, "CNAME pendant"));
            blocking = true;
        }

        if (dns.Dnssec == DnssecStatus.Broken)
        {
            deductions.Add(new(30, "DNSSEC rompu"));
        }

        AddCapped(deductions, DnsAnalysis.MailIssues(dns.Mail), 5, 15, "Messagerie : ");
        if (DnsAnalysis.CaaMismatch(dns, ssl) is not null)
        {
            deductions.Add(new(10, "Politique CAA incompatible"));
        }

        if (DnsAnalysis.DelegationIssues(dns).Count > 0)
        {
            deductions.Add(new(10, "Délégation incohérente"));
        }

        return blocking;
    }

    private static bool GradeRegistration(List<GradeDeduction> deductions, DomainRegistrationSnapshot registration, DateTimeOffset now)
    {
        var blocking = false;
        if (DomainRegistrationAnalysis.CriticalStatuses(registration.Statuses).Count > 0)
        {
            deductions.Add(new(50, "Statut critique du nom de domaine"));
            blocking = true;
        }

        if (registration.ExpiresAt is { } expiresAt)
        {
            switch (ExpirationEvaluator.Evaluate(expiresAt, now))
            {
                case ExpirationSeverity.Expired:
                    deductions.Add(new(60, "Nom de domaine expiré"));
                    blocking = true;
                    break;
                case ExpirationSeverity.Critical:
                    deductions.Add(new(30, "Nom de domaine expirant sous 7 jours"));
                    break;
                case ExpirationSeverity.Warning:
                    deductions.Add(new(15, "Nom de domaine expirant sous 14 jours"));
                    break;
                case ExpirationSeverity.Notice:
                    deductions.Add(new(5, "Nom de domaine expirant sous 30 jours"));
                    break;
            }
        }

        if (registration.TransferLocked == false)
        {
            deductions.Add(new(5, "Verrou de transfert absent"));
        }

        return blocking;
    }

    private static void GradeHttp(List<GradeDeduction> deductions, HttpCheckSnapshot http)
    {
        if (!http.Succeeded)
        {
            deductions.Add(new(30, "Site indisponible"));
            return;
        }

        AddCapped(deductions, HttpAnalysis.HeaderIssues(http), 3, 15, "Site web : ");
        if (http.KeywordFound == false)
        {
            deductions.Add(new(10, "Contenu attendu absent"));
        }
    }

    /// <summary>One deduction per issue, the total being capped so that one area cannot hide the others.</summary>
    private static void AddCapped(List<GradeDeduction> deductions, IReadOnlyList<string> issues, int points, int cap, string prefix)
    {
        var remaining = cap;
        foreach (var issue in issues)
        {
            var lost = Math.Min(points, remaining);
            if (lost == 0)
            {
                break;
            }

            deductions.Add(new(lost, prefix + issue));
            remaining -= lost;
        }
    }
}
