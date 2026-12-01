using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

public sealed record LocalCertificateStatus(
    string Subject,
    string Thumbprint,
    DateTime NotBefore,
    DateTime NotAfter,
    IReadOnlyList<string> Hosts);

/// <summary>Installation-wide TLS material; callers require server administration rights (docs/security.md §5).</summary>
public sealed partial class LocalCertificateService : IDisposable
{
    private readonly LocalHttpsOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<LocalCertificateService> _logger;
    private readonly Lock _gate = new();
    private readonly List<X509Certificate2> _certificates = [];
    private X509Certificate2? _current;

    private static X509KeyStorageFlags KeyStorageFlags =>
        OperatingSystem.IsWindows() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;

    public LocalCertificateService(IOptions<LocalHttpsOptions> options, TimeProvider timeProvider, ILogger<LocalCertificateService> logger)
    {
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;

        if (Enabled)
        {
            if (File.Exists(_options.CertificatePath))
            {
                _current = X509CertificateLoader.LoadPkcs12FromFile(
                    _options.CertificatePath, _options.Password, KeyStorageFlags);
                if (!_current.HasPrivateKey || !_current.Extensions.OfType<X509SubjectAlternativeNameExtension>().Any())
                {
                    _current.Dispose();
                    throw new InvalidOperationException("The local HTTPS certificate must contain a private key and subject alternative names.");
                }

                _certificates.Add(_current);
            }
            else
            {
                Generate(string.Join(", ", _options.Hosts), 365, null);
            }
        }
    }

    public bool Enabled => _options.Enabled;

    public X509Certificate2 GetCertificate()
    {
        lock (_gate)
        {
            return _current ?? throw new InvalidOperationException("Local HTTPS is disabled.");
        }
    }

    public LocalCertificateStatus? GetStatus()
    {
        lock (_gate)
        {
            if (_current is null)
            {
                return null;
            }

            var san = _current.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
            return new(_current.Subject, _current.GetCertHashString(HashAlgorithmName.SHA256), _current.NotBefore.ToUniversalTime(), _current.NotAfter.ToUniversalTime(),
                [.. san.EnumerateDnsNames(), .. san.EnumerateIPAddresses().Select(address => address.ToString())]);
        }
    }

    public byte[] ExportPublicCertificate()
    {
        lock (_gate)
        {
            return GetCertificate().Export(X509ContentType.Cert);
        }
    }

    public void Generate(string hosts, int validityDays, Guid? actorId)
    {
        if (!Enabled)
        {
            throw new InvalidOperationException("Local HTTPS is disabled.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(validityDays, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(validityDays, 397);
        var names = ParseHosts(hosts);
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=CertSight local HTTPS", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        foreach (var name in names)
        {
            if (IPAddress.TryParse(name, out var address))
            {
                san.AddIpAddress(address);
            }
            else
            {
                san.AddDnsName(name);
            }
        }

        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], true));
        var now = _timeProvider.GetUtcNow();
        using var generated = request.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(validityDays));
        var pfx = generated.Export(X509ContentType.Pkcs12, _options.Password);
        try
        {
            lock (_gate)
            {
                var replacement = X509CertificateLoader.LoadPkcs12(pfx, _options.Password, KeyStorageFlags);
                try
                {
                    Persist(pfx);
                }
                catch
                {
                    replacement.Dispose();
                    throw;
                }

                _certificates.Add(replacement);
                _current = replacement;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
        }

        LogGenerated(_logger, actorId);
    }

    private static string[] ParseHosts(string hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        var names = hosts.Split([',', '\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length is < 1 or > 20 || hosts.Length > 4096)
        {
            throw new ArgumentException("Indiquez entre 1 et 20 noms DNS ou adresses IP (4 096 caractères maximum).", nameof(hosts));
        }

        List<string> normalized = [];
        foreach (var name in names)
        {
            if (IPAddress.TryParse(name, out var address))
            {
                normalized.Add(address.ToString());
                continue;
            }

            string ascii;
            try
            {
                ascii = new IdnMapping().GetAscii(name.TrimEnd('.')).ToLowerInvariant();
            }
            catch (ArgumentException)
            {
                throw new ArgumentException("Un nom DNS est invalide.", nameof(hosts));
            }

            if (ascii.Length > 253 || ascii.Split('.').Any(label =>
                label.Length is < 1 or > 63 || label[0] == '-' || label[^1] == '-'
                || label.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-')))
            {
                throw new ArgumentException("Utilisez des noms DNS ou des adresses IP, sans URL, port ni caractère générique.", nameof(hosts));
            }

            normalized.Add(ascii);
        }

        return normalized.Distinct(StringComparer.Ordinal).ToArray();
    }

    private void Persist(byte[] pfx)
    {
        var directory = Path.GetDirectoryName(_options.CertificatePath)!;
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var temporaryPath = Path.Combine(directory, $".certsight-{Guid.NewGuid():N}.tmp");
        try
        {
            var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(temporaryPath, fileOptions))
            {
                stream.Write(pfx);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _options.CertificatePath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    public void Dispose()
    {
        // Keep replaced keys alive for in-flight TLS handshakes (docs/security.md §5).
        lock (_gate)
        {
            foreach (var certificate in _certificates)
            {
                certificate.Dispose();
            }

            _certificates.Clear();
            _current = null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Local HTTPS certificate generated by {ActorId}.")]
    private static partial void LogGenerated(ILogger logger, Guid? actorId);
}
