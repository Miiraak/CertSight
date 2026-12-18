namespace CertSight.Core.Monitoring;

/// <summary>Rules on registration data: EPP statuses (RFC 5731) and declared name servers.</summary>
public static class DomainRegistrationAnalysis
{
    // Normalized EPP status (letters only, lower case) to its meaning.
    private static readonly Dictionary<string, string> _criticalStatuses = new(StringComparer.Ordinal)
    {
        ["clienthold"] = "suspendu par le bureau d'enregistrement (clientHold) : le domaine n'est plus publié dans le DNS",
        ["serverhold"] = "suspendu par le registre (serverHold) : le domaine n'est plus publié dans le DNS",
        ["redemptionperiod"] = "en période de rédemption (redemptionPeriod) : le domaine a expiré et va être supprimé",
        ["pendingdelete"] = "suppression en cours (pendingDelete)",
        ["pendingrestore"] = "restauration en cours (pendingRestore)",
    };

    /// <summary>
    /// <c>client transfer prohibited</c> (RDAP), <c>clientTransferProhibited https://icann.org/epp#…</c> (WHOIS) and
    /// <c>clientTransferProhibited</c> all become <c>clienttransferprohibited</c>.
    /// </summary>
    public static string NormalizeStatus(string status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var token = status.Trim();
        var link = token.IndexOf(" http", StringComparison.OrdinalIgnoreCase);
        if (link > 0)
        {
            token = token[..link];
        }

        return new string([.. token.Where(char.IsAsciiLetter).Select(char.ToLowerInvariant)]);
    }

    /// <returns>The meaning of each critical status, in the order received.</returns>
    public static IReadOnlyList<string> CriticalStatuses(IEnumerable<string> statuses)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        return [.. statuses.Select(NormalizeStatus).Distinct().Where(_criticalStatuses.ContainsKey).Select(s => _criticalStatuses[s])];
    }

    /// <param name="eppRegistry">The registry applies the ICANN EPP profile, where a domain without transfer lock is unprotected.</param>
    /// <returns>
    /// <see langword="true"/> when a transfer lock is set, <see langword="false"/> when an EPP registry publishes none,
    /// <see langword="null"/> when it cannot be told (no status, or a registry that does not use EPP locks).
    /// </returns>
    public static bool? TransferLocked(IReadOnlyCollection<string> statuses, bool eppRegistry)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        if (statuses.Count == 0)
        {
            return null;
        }

        if (statuses.Select(NormalizeStatus).Any(s => s is "clienttransferprohibited" or "servertransferprohibited"))
        {
            return true;
        }

        return eppRegistry ? false : null;
    }

    /// <summary>Lower case, without the final dot, without duplicates, sorted.</summary>
    public static IReadOnlyList<string> NormalizeNameServers(IEnumerable<string> nameServers)
    {
        ArgumentNullException.ThrowIfNull(nameServers);
        return [.. nameServers
            .Select(n => n.Trim().TrimEnd('.').ToLowerInvariant())
            .Where(n => n.Length is > 0 and <= 253)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }
}
