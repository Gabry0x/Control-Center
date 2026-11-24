using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PcControlCenter.Agent.Services;

/// <summary>Creates (once) a self-signed TLS certificate. The Android app pins its SHA-256 fingerprint at pairing time.</summary>
public static class CertificateProvider
{
    public static X509Certificate2 LoadOrCreate(string dataDirectory, string agentName)
    {
        var path = Path.Combine(dataDirectory, "agent-cert.bin");
        if (File.Exists(path))
        {
            var cert = new X509Certificate2(SecretProtector.ReadProtected(path), (string?)null, X509KeyStorageFlags.Exportable);
            if (cert.NotAfter > DateTime.UtcNow.AddDays(30)) return cert;
        }
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=PC Control Center Agent ({agentName})", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddDnsName(agentName);
        request.CertificateExtensions.Add(san.Build());
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        var pfx = created.Export(X509ContentType.Pfx);
        SecretProtector.WriteProtected(path, pfx);
        return new X509Certificate2(pfx, (string?)null, X509KeyStorageFlags.Exportable);
    }

    public static string Fingerprint(X509Certificate2 cert) => Convert.ToHexString(SHA256.HashData(cert.RawData));
}
