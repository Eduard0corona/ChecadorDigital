using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Jornada.IntegrationTests.Support;

/// <summary>Self-signed certificates of one run (base 64 PFX, as Key Vault hands them through the configuration), never a real one.</summary>
internal static class TestCertificates
{
    public static string CreatePfx(string subject, X509KeyUsageFlags usage)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, critical: true));
        var now = TimeProvider.System.GetUtcNow();
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(90));
        return Convert.ToBase64String(certificate.Export(X509ContentType.Pfx));
    }
}
