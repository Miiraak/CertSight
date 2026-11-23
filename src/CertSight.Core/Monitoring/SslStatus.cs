namespace CertSight.Core.Monitoring;

/// <summary>Overall state of a domain's certificate, from worst to best.</summary>
public enum SslStatus
{
    NotChecked,
    Unreachable,
    Expired,

    /// <summary>Untrusted chain or host name not covered.</summary>
    Invalid,

    Critical,
    Warning,
    Notice,
    Valid,
}

public static class SslStatusEvaluator
{
    public static SslStatus Evaluate(SslCertificateSnapshot? snapshot, DateTimeOffset now)
    {
        if (snapshot is null)
        {
            return SslStatus.NotChecked;
        }

        if (!snapshot.Succeeded || snapshot.NotAfter is not { } notAfter)
        {
            return SslStatus.Unreachable;
        }

        var expiration = ExpirationEvaluator.Evaluate(notAfter, now);
        if (expiration == ExpirationSeverity.Expired)
        {
            return SslStatus.Expired;
        }

        if (!snapshot.ChainValid || !snapshot.HostnameMatches)
        {
            return SslStatus.Invalid;
        }

        return expiration switch
        {
            ExpirationSeverity.Critical => SslStatus.Critical,
            ExpirationSeverity.Warning => SslStatus.Warning,
            ExpirationSeverity.Notice => SslStatus.Notice,
            _ => SslStatus.Valid,
        };
    }
}
