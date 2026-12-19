using Jarvis.Middleware.Data;
using System.Security.Cryptography.X509Certificates;

namespace Jarvis.Middleware.Security;

public static class DeviceAdmin
{
    public static void Run(string[] args, string dbPath)
    {
        if (args.Length == 4 && args[1] == "approve")
        {
            using var certificate = X509CertificateLoader.LoadCertificateFromFile(args[3]);
            var fingerprint = DeviceCertificate.Fingerprint(certificate);
            new Store(dbPath).ApproveDevice(args[2], fingerprint);
            Console.WriteLine($"Approved one device for project {args[2]}: {fingerprint}");
            return;
        }
        if (args.Length is 3 or 4 && args[1] == "revoke")
        {
            new Store(dbPath).RevokeDevice(args[2], args.Length == 4 ? args[3] : null);
            Console.WriteLine($"Revoked device for project {args[2]}");
            return;
        }
        Console.Error.WriteLine("Use: device approve <project> <client-cert.pem> | device revoke <project> [certificate-fingerprint]");
    }
}
