namespace CertSight.Core.Monitoring;

/// <summary>Rules applied to a successful certificate check (docs/architecture.md §6).</summary>
public static class SslAnalysis
{
    public const int MinRsaKeySize = 2048;
    public const int MinEcKeySize = 256;

    /// <summary>Weak protocol, key or signature, and missing Certificate Transparency proof. Empty when nothing is weak.</summary>
    public static IReadOnlyList<string> Weaknesses(SslCertificateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var weaknesses = new List<string>();
        if (!snapshot.Succeeded)
        {
            return weaknesses;
        }

        if (snapshot.TlsProtocol is "TLS 1.0" or "TLS 1.1" or "SSL 3.0" or "SSL 2.0")
        {
            weaknesses.Add($"protocole négocié obsolète ({snapshot.TlsProtocol})");
        }

        if (snapshot.LegacyProtocols is { Length: > 0 } legacy)
        {
            weaknesses.Add($"protocoles obsolètes encore acceptés ({string.Join(", ", legacy)})");
        }

        if (snapshot.KeySize is { } size
            && ((snapshot.KeyAlgorithm == "RSA" && size < MinRsaKeySize) || (snapshot.KeyAlgorithm == "ECDSA" && size < MinEcKeySize)))
        {
            weaknesses.Add($"clé {snapshot.KeyAlgorithm} de {size} bits");
        }

        if (IsWeakSignature(snapshot.SignatureAlgorithm))
        {
            weaknesses.Add($"signature {snapshot.SignatureAlgorithm}");
        }

        foreach (var element in snapshot.Chain.Where(e => !e.IsSelfSigned && IsWeakSignature(e.SignatureAlgorithm)))
        {
            weaknesses.Add($"intermédiaire signé en {element.SignatureAlgorithm} ({element.Subject})");
        }

        if (snapshot.ChainValid && !snapshot.SelfSigned && snapshot.SctCount == 0)
        {
            weaknesses.Add("aucune preuve Certificate Transparency (SCT) dans le certificat");
        }

        return weaknesses;
    }

    /// <summary>The intermediate certificate that expires first, if it expires before the leaf certificate.</summary>
    public static CertificateChainElement? IntermediateExpiringFirst(SslCertificateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot is { Succeeded: true, NotAfter: { } notAfter }
            ? snapshot.Chain.Where(e => !e.IsSelfSigned && e.NotAfter < notAfter).MinBy(e => e.NotAfter)
            : null;
    }

    /// <summary>Addresses that fail or present another certificate than the others (load balancers out of sync).</summary>
    public static IReadOnlyList<TlsEndpointResult> InconsistentEndpoints(SslCertificateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Endpoints.Count < 2)
        {
            return [];
        }

        var failed = snapshot.Endpoints.Where(e => e.Thumbprint is null).ToList();
        var distinct = snapshot.Endpoints.Where(e => e.Thumbprint is not null).Select(e => e.Thumbprint).Distinct().Count();
        return distinct > 1
            ? [.. snapshot.Endpoints.Where(e => e.Thumbprint is null || e.Thumbprint != snapshot.Thumbprint)]
            : failed;
    }

    /// <summary>
    /// True when the issuing authority changed: the organization (<c>O=</c>) of the issuer differs, or the whole name when it
    /// has no organization. A renewal by the same authority through another intermediate (e.g. R10 then R11) is not a change.
    /// </summary>
    public static bool IsAnotherAuthority(string? previousIssuer, string? issuer) =>
        previousIssuer is not null && issuer is not null
        && !string.Equals(Authority(previousIssuer), Authority(issuer), StringComparison.OrdinalIgnoreCase);

    /// <summary>Organization (<c>O=</c>) of an issuer name, or the whole name when it has none.</summary>
    public static string Authority(string issuer)
    {
        try
        {
            var name = new System.Security.Cryptography.X509Certificates.X500DistinguishedName(issuer);
            return name.EnumerateRelativeDistinguishedNames()
                .Where(rdn => !rdn.HasMultipleElements && rdn.GetSingleElementType().Value == "2.5.4.10")
                .Select(rdn => rdn.GetSingleElementValue())
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? issuer;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return issuer;
        }
    }

    private static bool IsWeakSignature(string? algorithm) =>
        algorithm is not null
        && (algorithm.StartsWith("sha1", StringComparison.OrdinalIgnoreCase) || algorithm.StartsWith("md5", StringComparison.OrdinalIgnoreCase)
            || algorithm.StartsWith("md2", StringComparison.OrdinalIgnoreCase));
}
