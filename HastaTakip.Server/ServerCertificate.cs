using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace HastaTakip.Server;

/// <summary>
/// Sunucunun kendi ürettiği sertifika: bağlantıyı şifreler. Windows'un sertifika deposuna yazılmaz, veri klasöründe durur. İstemciler onu
/// parmak izinden tanır; dosya silinirse yeni sertifika oluşur ve istemci paketinin yeniden hazırlanması gerekir.
/// </summary>
public static class ServerCertificate
{
    public static X509Certificate2 LoadOrCreate(string dataFolder)
    {
        var path = Path.Combine(dataFolder, "sunucu.pfx");
        if (!File.Exists(path))
        {
            using var key = RSA.Create(3072);
            var request = new CertificateRequest("CN=HastaTakip", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName(Environment.MachineName);
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
            using var created = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(15));
            File.WriteAllBytes(path, created.Export(X509ContentType.Pkcs12));
        }
        return X509CertificateLoader.LoadPkcs12FromFile(path, null, X509KeyStorageFlags.UserKeySet);
    }
}
