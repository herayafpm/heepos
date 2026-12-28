using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace HeePOS.Services;

/// <summary>
/// Sertifikat self-signed per pengguna Windows untuk TLS LAN/dasbor web HeePOS.
/// Disimpan di certificate store CurrentUser\My agar stabil antar restart.
/// Terminal mem-pin fingerprint sertifikat host setelah pairing pertama (TOFU).
/// </summary>
public static class LanCertificate
{
    private const string Subject = "CN=HeePOS LAN";

    public static X509Certificate2 GetOrCreate()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var existing = store.Certificates
            .Find(X509FindType.FindBySubjectDistinguishedName, Subject, validOnly: false)
            .OfType<X509Certificate2>()
            .Where(c => c.HasPrivateKey && c.NotAfter > DateTime.Now.AddDays(1))
            .OrderByDescending(c => c.NotAfter)
            .FirstOrDefault();
        if (existing is not null) return existing;
        using var created = CreateSelfSigned();
        store.Add(created);
        var saved = store.Certificates
            .Find(X509FindType.FindByThumbprint, created.Thumbprint, validOnly: false)
            .OfType<X509Certificate2>()
            .FirstOrDefault(c => c.HasPrivateKey);
        return saved ?? X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
    }

    /// <summary>Membuat sertifikat self-signed baru tanpa menyimpannya ke certificate store.</summary>
    public static X509Certificate2 CreateSelfSigned()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(Subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
        var eku = new OidCollection { new("1.3.6.1.5.5.7.3.1") };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(eku, false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddDnsName(Environment.MachineName);
        san.AddIpAddress(IPAddress.Loopback);
        san.AddIpAddress(IPAddress.IPv6Loopback);
        request.CertificateExtensions.Add(san.Build());
        return request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5));
    }

    /// <summary>
    /// Menghapus sertifikat HeePOS LAN yang ada dan membuat sertifikat baru. Semua
    /// terminal yang mem-pin fingerprint lama harus menghapus pin / memasangkan ulang.
    /// </summary>
    public static X509Certificate2 Rotate()
    {
        using (var store = new X509Store(StoreName.My, StoreLocation.CurrentUser))
        {
            store.Open(OpenFlags.ReadWrite);
            var existing = store.Certificates
                .Find(X509FindType.FindBySubjectDistinguishedName, Subject, validOnly: false)
                .OfType<X509Certificate2>()
                .ToList();
            foreach (var cert in existing)
            {
                store.Remove(cert);
                cert.Dispose();
            }
        }
        return GetOrCreate();
    }

    public static string Fingerprint(X509Certificate2 certificate)
        => Convert.ToHexString(SHA256.HashData(certificate.RawData)).ToLowerInvariant();
}
