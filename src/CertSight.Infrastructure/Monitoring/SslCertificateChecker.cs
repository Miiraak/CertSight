using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using CertSight.Core.Monitoring;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

public sealed class SslCertificateChecker(IOptions<MonitoringOptions> options, ServerNetworkPolicy? networkPolicy = null) : ISslCertificateChecker
{
    public async Task<SslCheckResult> CheckAsync(string hostname, int port, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Value.CheckTimeout);

        SslCheckResult? captured = null;

        try
        {
            var allowPrivate = networkPolicy is null
                ? options.Value.AllowPrivateAddresses
                : await networkPolicy.AllowsPrivateAddressesAsync(timeout.Token);
            var address = await NetworkGuard.ResolveAsync(hostname, allowPrivate, timeout.Token);

            using var client = new TcpClient(address.AddressFamily);
            await client.ConnectAsync(address, port, timeout.Token);

#pragma warning disable CA5359 // Inspection only: no data is sent over the connection.
            using var stream = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (_, certificate, chain, errors) =>
            {
                // Always accept: the certificate is recorded even when invalid.
                if (certificate is not null)
                {
                    captured = Describe(certificate, chain, errors);
                }

                return true;
            });

#pragma warning restore CA5359

            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = hostname }, timeout.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A certificate captured before a later handshake failure is still worth keeping.
            return captured ?? SslCheckResult.Failure(ex is OperationCanceledException ? "Délai dépassé." : ex.Message);
        }

        return captured ?? SslCheckResult.Failure("Aucun certificat présenté.");
    }

    private static SslCheckResult Describe(X509Certificate certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        using var cert = new X509Certificate2(certificate);
        var sans = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
            .SelectMany(e => e.EnumerateDnsNames())
            .Order(StringComparer.Ordinal)
            .ToList();
        var chainStatus = chain is null
            ? null
            : string.Join(", ", chain.ChainStatus.Where(s => s.Status != X509ChainStatusFlags.NoError).Select(s => s.Status.ToString()));

        return new SslCheckResult(
            true,
            null,
            cert.Subject,
            cert.Issuer,
            new DateTimeOffset(cert.NotBefore.ToUniversalTime(), TimeSpan.Zero),
            new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero),
            cert.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256),
            sans,
            !errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors) && !errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable),
            string.IsNullOrEmpty(chainStatus) ? null : chainStatus,
            !errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch));
    }
}
