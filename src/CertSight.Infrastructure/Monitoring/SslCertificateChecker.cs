using System.Formats.Asn1;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CertSight.Core.Monitoring;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Reads the certificate presented by a host (docs/security.md §3.3). Every connection targets an address validated by
/// <see cref="NetworkGuard"/>. The chain is built without downloading missing certificates (AIA) and without online
/// revocation checks (OCSP/CRL): both would open connections that bypass the guard.
/// </summary>
public sealed class SslCertificateChecker(IOptions<MonitoringOptions> options, ServerNetworkPolicy networkPolicy) : ISslCertificateChecker
{
    private const string SctExtensionOid = "1.3.6.1.4.1.11129.2.4.2";

    public async Task<SslCheckResult> CheckAsync(string hostname, int port, SslCheckOptions checkOptions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkOptions);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Value.CheckTimeout);

        try
        {
            var allowPrivate = await networkPolicy.AllowsPrivateAddressesAsync(timeout.Token);
            var addresses = await NetworkGuard.ResolveAllAsync(hostname, allowPrivate, timeout.Token);
            var allAddresses = checkOptions.Analyses.HasFlag(AnalysisOptions.SslAllAddresses);
            var targets = allAddresses ? addresses.Take(SslCertificateSnapshot.MaxEndpoints).ToList() : [addresses[0]];
            var attempts = await Task.WhenAll(targets.Select(address => HandshakeAsync(hostname, address, port, checkOptions.Mode, timeout.Token)));

            // Addresses of a family this server cannot reach (IPv6 without a route) are not tested rather than failed.
            if (allAddresses && attempts.Any(a => !a.LocallyUnreachable))
            {
                targets = [.. targets.Where((_, i) => !attempts[i].LocallyUnreachable)];
                attempts = [.. attempts.Where(a => !a.LocallyUnreachable)];
            }

            var results = attempts.Select(a => a.Result).ToArray();

            // The certificate that expires first is the one that matters for alerts.
            var primaryIndex = Array.FindIndex(results, r => r.Succeeded);
            if (primaryIndex < 0)
            {
                return results[0];
            }

            for (var i = 0; i < results.Length; i++)
            {
                if (results[i].Succeeded && results[i].NotAfter < results[primaryIndex].NotAfter)
                {
                    primaryIndex = i;
                }
            }

            var primary = results[primaryIndex];
            if (allAddresses)
            {
                primary = primary with
                {
                    Endpoints = [.. targets.Select((address, i) => new TlsEndpointResult(
                        address.ToString(), results[i].Succeeded ? results[i].Thumbprint : null, results[i].NotAfter, results[i].Error)),
                    ],
                };
            }

            if (checkOptions.Analyses.HasFlag(AnalysisOptions.SslLegacyProtocols))
            {
                try
                {
                    primary = primary with
                    {
                        LegacyProtocols = await LegacyTlsProbe.AcceptedProtocolsAsync(
                            hostname, targets[primaryIndex], port, checkOptions.Mode, timeout.Token),
                    };
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Best effort: a probe that runs out of time leaves the protocols "not tested" and keeps the certificate.
                }
            }

            return primary;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return SslCheckResult.Failure(ex is OperationCanceledException ? "Délai dépassé." : ex.Message);
        }
    }

    private static async Task<(SslCheckResult Result, bool LocallyUnreachable)> HandshakeAsync(
        string hostname, IPAddress address, int port, TlsMode mode, CancellationToken cancellationToken)
    {
        SslCheckResult? captured = null;
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            await client.ConnectAsync(address, port, cancellationToken);
            var network = client.GetStream();
            if (mode == TlsMode.SmtpStartTls)
            {
                await SmtpStartTls.NegotiateAsync(network, cancellationToken);
            }

#pragma warning disable CA5359 // Inspection only: no data is sent over the connection.
            using var stream = new SslStream(network, leaveInnerStreamOpen: false, (_, certificate, chain, errors) =>
            {
                // Always accept: the certificate is recorded even when invalid.
                if (certificate is not null)
                {
                    captured = Describe(certificate, chain, errors);
                }

                return true;
            });
#pragma warning restore CA5359

            await stream.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = hostname,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                    CertificateChainPolicy = new X509ChainPolicy
                    {
                        DisableCertificateDownloads = true,
                        RevocationMode = X509RevocationMode.NoCheck,
                    },
                },
                cancellationToken);
            return (captured is null
                ? SslCheckResult.Failure("Aucun certificat présenté.")
                : captured with { TlsProtocol = ProtocolName(stream.SslProtocol), CipherSuite = stream.NegotiatedCipherSuite.ToString() }, false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A certificate captured before a later handshake failure is still worth keeping.
            var locallyUnreachable = captured is null
                && ex is SocketException { SocketErrorCode: SocketError.NetworkUnreachable or SocketError.AddressFamilyNotSupported };
            return (captured ?? SslCheckResult.Failure(ex is OperationCanceledException ? "Délai dépassé." : ex.Message), locallyUnreachable);
        }
    }

    internal static string? ProtocolName(SslProtocols protocol) => (int)protocol switch
    {
        0x3000 => "TLS 1.3",
        0x0C00 => "TLS 1.2",
        0x0300 => "TLS 1.1",
        0x00C0 => "TLS 1.0",
        0x0030 => "SSL 3.0",
        0x000C => "SSL 2.0",
        _ => null,
    };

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
        var elements = chain is null
            ? []
            : chain.ChainElements.Skip(1).Take(SslCertificateSnapshot.MaxChainLength).Select(e => new CertificateChainElement(
                e.Certificate.Subject, e.Certificate.Issuer, new DateTimeOffset(e.Certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero),
                e.Certificate.SignatureAlgorithm.FriendlyName)).ToList();
        var (keyAlgorithm, keySize) = DescribeKey(cert);

        return new SslCheckResult(
            true,
            null,
            cert.Subject,
            cert.Issuer,
            new DateTimeOffset(cert.NotBefore.ToUniversalTime(), TimeSpan.Zero),
            new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero),
            cert.GetCertHashString(HashAlgorithmName.SHA256),
            sans,
            !errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors) && !errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable),
            string.IsNullOrEmpty(chainStatus) ? null : chainStatus,
            !errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
        {
            KeyAlgorithm = keyAlgorithm,
            KeySize = keySize,
            SignatureAlgorithm = cert.SignatureAlgorithm.FriendlyName ?? cert.SignatureAlgorithm.Value,
            SelfSigned = cert.SubjectName.RawData.AsSpan().SequenceEqual(cert.IssuerName.RawData),
            SctCount = CountScts(cert),
            Chain = elements,
        };
    }

    private static (string? Algorithm, int? Size) DescribeKey(X509Certificate2 cert)
    {
        using (var rsa = cert.GetRSAPublicKey())
        {
            if (rsa is not null)
            {
                return ("RSA", rsa.KeySize);
            }
        }

        using (var ecdsa = cert.GetECDsaPublicKey())
        {
            if (ecdsa is not null)
            {
                return ("ECDSA", ecdsa.KeySize);
            }
        }

        return (cert.PublicKey.Oid.FriendlyName ?? cert.PublicKey.Oid.Value, null);
    }

    /// <summary>Counts the SCTs of the embedded list (RFC 6962 §3.3): an OCTET STRING holding length-prefixed entries.</summary>
    internal static int CountScts(X509Certificate2 cert)
    {
        var extension = cert.Extensions[SctExtensionOid];
        if (extension is null)
        {
            return 0;
        }

        try
        {
            var list = AsnDecoder.ReadOctetString(extension.RawData, AsnEncodingRules.DER, out _);
            if (list.Length < 2 || (list[0] << 8 | list[1]) != list.Length - 2)
            {
                return 0;
            }

            var count = 0;
            for (var offset = 2; offset + 2 <= list.Length; count++)
            {
                offset += 2 + (list[offset] << 8 | list[offset + 1]);
                if (offset > list.Length)
                {
                    return 0;
                }
            }

            return count;
        }
        catch (AsnContentException)
        {
            return 0;
        }
    }
}
