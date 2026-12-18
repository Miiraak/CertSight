using System.Globalization;

namespace CertSight.Core.Monitoring;

/// <summary>
/// Latest results of a domain. <c>*Failures</c> count the consecutive failed checks, most recent first;
/// <see cref="HttpBaselineMs"/> is the usual response time of the site (<see cref="HttpAnalysis.Baseline"/>).
/// </summary>
public sealed record DomainSignals(
    SslCertificateSnapshot? Ssl,
    DnsRecordSnapshot? Dns,
    DomainRegistrationSnapshot? Registration,
    int SslFailures,
    int DnsFailures,
    HttpCheckSnapshot? Http = null,
    int HttpFailures = 0,
    int? HttpBaselineMs = null);

/// <summary>Turns the latest results of a domain into the alert conditions that currently hold (docs/ROADMAP.md, S05-03).</summary>
public static class AlertEvaluator
{
    public const int RepeatedFailureThreshold = 3;

    /// <param name="thresholds">Thresholds of the account and domain; <see cref="AlertThresholds.Default"/> when omitted.</param>
    public static IReadOnlyList<AlertCondition> Evaluate(DomainSignals signals, DateTimeOffset now, AlertThresholds? thresholds = null)
    {
        ArgumentNullException.ThrowIfNull(signals);
        thresholds ??= AlertThresholds.Default;
        var failureThreshold = thresholds.FailureThreshold;
        var conditions = new List<AlertCondition>();

        if (signals.Ssl is { Succeeded: true, NotAfter: { } notAfter } ssl)
        {
            if (ExpirationSeverityToAlert(thresholds.Evaluate(notAfter, now)) is { } severity)
            {
                conditions.Add(new(AlertType.SslExpiration, severity, ExpirationText("Le certificat", notAfter, now)));
            }

            if (!ssl.ChainValid || !ssl.HostnameMatches)
            {
                var reasons = new List<string>();
                if (ssl.SelfSigned)
                {
                    reasons.Add("certificat auto-signé");
                }
                else if (!ssl.ChainValid)
                {
                    reasons.Add("chaîne de certification non fiable" + (ssl.ChainStatus is { Length: > 0 } status ? $" ({status})" : ""));
                }

                if (!ssl.HostnameMatches)
                {
                    reasons.Add("nom d'hôte non couvert par le certificat");
                }

                conditions.Add(new(AlertType.SslInvalid, AlertSeverity.Critical, "Certificat invalide : " + string.Join(" ; ", reasons) + "."));
            }

            if (ssl.CertificateChanged)
            {
                conditions.Add(new(AlertType.SslChanged, AlertSeverity.Info, "Le certificat présenté a changé depuis le contrôle précédent."));
            }

            if (ssl.IssuerChanged)
            {
                conditions.Add(new(
                    AlertType.SslIssuerChanged, AlertSeverity.Warning, $"L'autorité émettrice du certificat a changé : {ssl.Issuer}."));
            }

            if (SslAnalysis.Weaknesses(ssl) is { Count: > 0 } weaknesses)
            {
                conditions.Add(new(
                    AlertType.SslWeakConfiguration, AlertSeverity.Warning, "Configuration TLS faible : " + string.Join(" ; ", weaknesses) + "."));
            }

            if (SslAnalysis.IntermediateExpiringFirst(ssl) is { } intermediate)
            {
                var intermediateSeverity = thresholds.Evaluate(intermediate.NotAfter, now) >= ExpirationSeverity.Critical
                    ? AlertSeverity.Critical
                    : AlertSeverity.Warning;
                conditions.Add(new(
                    AlertType.SslIntermediateExpiration, intermediateSeverity,
                    $"{ExpirationText("Le certificat intermédiaire " + intermediate.Subject, intermediate.NotAfter, now)} Il expire avant le certificat du serveur."));
            }

            if (SslAnalysis.InconsistentEndpoints(ssl) is { Count: > 0 } endpoints)
            {
                conditions.Add(new(
                    AlertType.SslEndpointMismatch, AlertSeverity.Warning,
                    "Les adresses du nom ne présentent pas le même certificat : "
                    + string.Join(" ; ", endpoints.Select(e => e.Address + " " + (e.Error ?? "autre certificat"))) + "."));
            }
        }

        if (signals.Dns is { Succeeded: true, HasChanges: true } dns)
        {
            conditions.Add(new(AlertType.DnsChanged, AlertSeverity.Info, "Modification DNS : " + string.Join(" ; ", dns.Changes) + "."));
        }

        if (signals.Dns is { Succeeded: true } latestDns)
        {
            AddDnsConditions(conditions, latestDns, signals.Ssl);
        }

        if (signals.Registration is { Succeeded: true, ExpiresAt: { } expiresAt }
            && ExpirationSeverityToAlert(thresholds.Evaluate(expiresAt, now)) is { } registrationSeverity)
        {
            conditions.Add(new(AlertType.DomainExpiration, registrationSeverity, ExpirationText("Le nom de domaine", expiresAt, now)));
        }

        if (signals.Registration is { Succeeded: true } registration)
        {
            AddRegistrationConditions(conditions, registration);
        }

        AddHttpConditions(conditions, signals, failureThreshold);

        var failing = new List<string>();
        if (signals.SslFailures >= failureThreshold)
        {
            failing.Add("SSL/TLS");
        }

        if (signals.DnsFailures >= failureThreshold)
        {
            failing.Add("DNS");
        }

        if (failing.Count > 0)
        {
            var error = (signals.SslFailures >= failureThreshold ? signals.Ssl?.Error : signals.Dns?.Error) is { Length: > 0 } e ? $" Dernière erreur : {e}" : "";
            conditions.Add(new(
                AlertType.RepeatedFailures, AlertSeverity.Warning,
                $"Les contrôles {string.Join(" et ", failing)} échouent de façon répétée.{error}"));
        }

        return conditions;
    }

    private static void AddDnsConditions(List<AlertCondition> conditions, DnsRecordSnapshot dns, SslCertificateSnapshot? ssl)
    {
        if (dns.DanglingCnameTarget is { } target)
        {
            conditions.Add(new(
                AlertType.DnsDanglingCname, AlertSeverity.Critical,
                $"Le CNAME pointe vers {target}, qui n'existe pas : un tiers pourrait prendre le contrôle du sous-domaine."));
        }

        if (dns.Dnssec == DnssecStatus.Broken)
        {
            conditions.Add(new(
                AlertType.DnssecBroken, AlertSeverity.Critical,
                "La délégation est signée (DNSSEC) mais le résolveur validant rejette la zone : le domaine est injoignable pour ces résolveurs."));
        }

        if (DnsAnalysis.MailIssues(dns.Mail) is { Count: > 0 } mail)
        {
            conditions.Add(new(AlertType.DnsMailSecurity, AlertSeverity.Warning, "Sécurité de la messagerie : " + string.Join(" ; ", mail) + "."));
        }

        if (DnsAnalysis.CaaMismatch(dns, ssl) is { } caa)
        {
            conditions.Add(new(AlertType.DnsCaaMismatch, AlertSeverity.Warning, caa));
        }

        if (DnsAnalysis.DelegationIssues(dns) is { Count: > 0 } delegation)
        {
            conditions.Add(new(AlertType.DnsDelegation, AlertSeverity.Warning, "Serveurs faisant autorité : " + string.Join(" ; ", delegation) + "."));
        }
    }

    private static void AddHttpConditions(List<AlertCondition> conditions, DomainSignals signals, int failureThreshold)
    {
        if (signals.HttpFailures >= failureThreshold)
        {
            conditions.Add(new(
                AlertType.HttpUnavailable, AlertSeverity.Critical,
                $"Le site ne répond pas correctement depuis {signals.HttpFailures} contrôles."
                + (signals.Http?.Error is { Length: > 0 } error ? $" Dernière erreur : {error}" : "")));
        }

        if (signals.Http is not { Succeeded: true } http)
        {
            return;
        }

        if (http.ResponseTimeMs is { } responseTime && signals.HttpBaselineMs is { } baseline && HttpAnalysis.IsSlow(responseTime, baseline))
        {
            conditions.Add(new(
                AlertType.HttpSlowResponse, AlertSeverity.Warning,
                $"Le site a répondu en {responseTime} ms, contre {baseline} ms habituellement."));
        }

        if (http.RemovedHeaders.Length > 0)
        {
            conditions.Add(new(
                AlertType.HttpSecurityHeaderRemoved, AlertSeverity.Warning,
                "En-têtes de sécurité retirés depuis le contrôle précédent : " + string.Join(", ", http.RemovedHeaders) + "."));
        }

        if (http.KeywordFound == false)
        {
            conditions.Add(new(AlertType.HttpContentMismatch, AlertSeverity.Warning, "Le contenu attendu est absent de la page."));
        }
    }

    private static void AddRegistrationConditions(List<AlertCondition> conditions, DomainRegistrationSnapshot registration)
    {
        if (DomainRegistrationAnalysis.CriticalStatuses(registration.Statuses) is { Count: > 0 } critical)
        {
            conditions.Add(new(
                AlertType.DomainStatusCritical, AlertSeverity.Critical, "Statut du nom de domaine : " + string.Join(" ; ", critical) + "."));
        }

        if (registration.RegistrarChanged)
        {
            conditions.Add(new(
                AlertType.DomainRegistrarChanged, AlertSeverity.Warning,
                $"Le bureau d'enregistrement du nom de domaine a changé : {registration.Registrar}. Vérifier qu'il s'agit d'un transfert prévu."));
        }

        if (registration.NameServersChanged)
        {
            conditions.Add(new(
                AlertType.DomainNameServersChanged, AlertSeverity.Warning,
                "Les serveurs de noms déclarés au registre ont changé : " + string.Join(", ", registration.NameServers) + "."));
        }

        if (registration.TransferLocked == false)
        {
            conditions.Add(new(
                AlertType.DomainTransferUnlocked, AlertSeverity.Info,
                "Le nom de domaine n'est pas verrouillé contre les transferts (clientTransferProhibited absent)."));
        }
    }

    private static AlertSeverity? ExpirationSeverityToAlert(ExpirationSeverity severity) => severity switch
    {
        ExpirationSeverity.Notice => AlertSeverity.Info,
        ExpirationSeverity.Warning => AlertSeverity.Warning,
        ExpirationSeverity.Critical or ExpirationSeverity.Expired => AlertSeverity.Critical,
        _ => null,
    };

    private static string ExpirationText(string subject, DateTimeOffset expiresAt, DateTimeOffset now)
    {
        var days = ExpirationEvaluator.DaysRemaining(expiresAt, now);
        var date = expiresAt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        return days < 0 ? $"{subject} a expiré le {date}." : $"{subject} expire dans {days} jour(s) ({date}).";
    }
}
