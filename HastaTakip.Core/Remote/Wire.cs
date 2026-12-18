using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace HastaTakip.Core.Remote;

/// <summary>
/// İstemci ile sunucu arasındaki dil. Her iş bir POST /api/{ad}: gövde, parametrelerin JSON dizisi; yanıt, dönen değer. Kullanıcıya
/// gösterilecek hatalar 400 ve <see cref="WireError"/> ile gelir.
/// </summary>
public static class Wire
{
    public const string VersionHeader = "X-HastaTakip-Surum";
    public const int SessionEnded = 401, ClientTooOld = 426;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>İlk iki hane tutmalı: üçüncüsü yalnız düzeltmedir, konuşma biçimini değiştirmez.</summary>
    public static string Version { get; } = typeof(Wire).Assembly.GetName().Version!.ToString(2);

    /// <summary>Oturum açmadan çağrılabilen işler.</summary>
    public const string Hello = nameof(Hello), Login = nameof(Login), CreateFirstUser = nameof(CreateFirstUser), Notice = nameof(Notice);
    public const string GetNoticeKey = nameof(GetNoticeKey), GetMe = nameof(GetMe), GetBackup = nameof(GetBackup);

    public static string Fingerprint(X509Certificate certificate) => Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
}

public sealed record WireError(string Error);
public sealed record HelloReply(string Version, bool NeedsFirstUser);
public sealed record LoginReply(string Token, AppUser User);

/// <summary>
/// Sunucunun adresi ve sertifikasının parmak izi (programın yanındaki sunucu.json; paketlerken yazılır). Sertifikayı sunucu kendisi
/// üretir, bu yüzden güven sertifika kurumundan değil bu parmak izinden gelir: başka bir bilgisayar sunucunun yerine geçemez.
/// </summary>
public sealed record ServerAddress(string Url, string Fingerprint)
{
    public const string FileName = "sunucu.json";

    public static ServerAddress? Find(string folder)
    {
        var path = Path.Combine(folder, FileName);
        return File.Exists(path) ? JsonSerializer.Deserialize<ServerAddress>(File.ReadAllText(path), Wire.Json) : null;
    }

    public bool Accepts(X509Certificate? certificate) =>
        certificate is not null && string.Equals(Wire.Fingerprint(certificate), Fingerprint, StringComparison.OrdinalIgnoreCase);
}
