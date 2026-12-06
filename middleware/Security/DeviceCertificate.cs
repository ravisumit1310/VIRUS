using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Jarvis.Middleware.Security;

public static class DeviceCertificate
{
    public static string Fingerprint(X509Certificate2 certificate) => Convert.ToHexString(SHA256.HashData(certificate.RawData));

    public static bool IsValid(X509Certificate2 certificate) =>
        certificate.NotBefore <= DateTime.Now && certificate.NotAfter >= DateTime.Now
        && certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>()
            .Any(extension => extension.EnhancedKeyUsages.Cast<Oid>()
                .Any(oid => oid.Value == "1.3.6.1.5.5.7.3.2"));
}
