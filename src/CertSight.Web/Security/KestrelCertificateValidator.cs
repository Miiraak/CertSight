using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CertSight.Web.Security;

internal static class KestrelCertificateValidator
{
    private const string CertificateSection = "Kestrel:Certificates:Default";

    public static void Validate(IConfiguration configuration)
    {
        var certificatePath = configuration[$"{CertificateSection}:Path"];
        var keyPath = configuration[$"{CertificateSection}:KeyPath"];
        if (certificatePath is null && keyPath is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(certificatePath) || string.IsNullOrWhiteSpace(keyPath))
        {
            throw new InvalidOperationException(
                "Pour activer le HTTPS direct, configurez le chemin du certificat PEM et celui de sa clé privée.");
        }

        try
        {
            var password = configuration[$"{CertificateSection}:Password"];
            using var certificate = string.IsNullOrEmpty(password)
                ? X509Certificate2.CreateFromPemFile(certificatePath, keyPath)
                : X509Certificate2.CreateFromEncryptedPemFile(certificatePath, password.AsSpan(), keyPath);
            if (!certificate.HasPrivateKey)
            {
                throw new CryptographicException("The PEM certificate has no private key.");
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            throw new InvalidOperationException(
                "Impossible de charger le certificat HTTPS monté. Vérifiez que les fichiers PEM sont présents, lisibles par APP_UID, et que la clé privée correspond. Si la clé est chiffrée, vérifiez son mot de passe.",
                exception);
        }
    }
}
