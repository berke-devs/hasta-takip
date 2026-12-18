using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HastaTakip.Core;
using HastaTakip.Core.Remote;

namespace HastaTakip.Desktop;

/// <summary>Bu bilgisayarda hatırlanan küçük şeyler (ayar.json). Çalışan ya da sağlık bilgisi yazılmaz.</summary>
public sealed class ClientSettings
{
    private readonly string _path;

    public ClientSettings(string folder)
    {
        _path = Path.Combine(folder, "ayar.json");
        if (!File.Exists(_path)) return;
        Saved? saved;
        try { saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path)); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return; } // bozuk dosya: program yine açılır, giriş sorulur
        (RememberedUser, NoticeKey, LastNoticeAt, Password, NoticeTimes, AutoStartOff, TrayTold) =
            (saved?.RememberedUser ?? "", saved?.NoticeKey ?? "", saved?.LastNoticeAt, Open(saved?.SealedPassword), saved?.NoticeTimes ?? "", saved?.AutoStartOff ?? false, saved?.TrayTold ?? false);
    }

    public string RememberedUser { get; set; } = "";

    /// <summary>Doluysa program giriş sormadan açılır. Dosyaya Windows'un bu kullanıcıya özel şifrelemesiyle yazılır: dosyayı alan başkası açamaz.</summary>
    public string Password { get; set; } = "";

    /// <summary>Doluysa bu bilgisayarda sabah bildirimi açıktır.</summary>
    public string NoticeKey { get; set; } = "";
    /// <summary>Bu bilgisayarda son bildirimin çıktığı an: aynı saatin bildirimi iki kez çıkmasın.</summary>
    public DateTime? LastNoticeAt { get; set; }
    /// <summary>Windows görevine en son yazılan bildirim saatleri; yönetici değiştirince görev yenilensin.</summary>
    public string NoticeTimes { get; set; } = "";
    /// <summary>Kullanıcı giriş penceresinde "Bilgisayar açılınca program da açılsın"ı kaldırdı.</summary>
    public bool AutoStartOff { get; set; }
    /// <summary>Çarpının programı kapatmadığı bu bilgisayarda bir kez söylendi.</summary>
    public bool TrayTold { get; set; }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        // Önce geçici dosyaya: yazarken elektrik kesilirse eski ayar bozulmasın.
        var part = _path + ".yeni";
        File.WriteAllText(part, JsonSerializer.Serialize(new Saved(RememberedUser, NoticeKey, LastNoticeAt, Seal(Password), NoticeTimes, AutoStartOff, TrayTold)));
        File.Move(part, _path, overwrite: true);
    }

    private static string? Seal(string password) => password.Length == 0 || !OperatingSystem.IsWindows() ? null
        : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser));

    private static string Open(string? sealedPassword)
    {
        if (string.IsNullOrEmpty(sealedPassword) || !OperatingSystem.IsWindows()) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(sealedPassword), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return ""; } // başka bilgisayardan kopyalanmış dosya: giriş sorulur
    }

    private sealed record Saved(string RememberedUser, string NoticeKey, DateTime? LastNoticeAt, string? SealedPassword = null, string? NoticeTimes = null,
        bool AutoStartOff = false, bool TrayTold = false);
}

/// <summary>
/// Bu bilgisayarın sabah bildirimi (sunuculu kullanımda). Denetimi ve maili sunucu yapar; burada yalnız "kaç kişi gecikti" bildirimi
/// çıkar. Kapatılamaz: programa girilen her bilgisayarda kendiliğinden açılır (kullanıcı isteği, 16.12.2026).
/// </summary>
public sealed class DesktopNotice(RemoteHealthService service, ClientSettings settings, Action<ReminderSettings> applyTask)
{
    /// <summary>
    /// Her girişte: açık değilse açar; yönetici saati değiştirmiş, program klasörü taşınmış, Windows görevi silinmiş ya da sunucu yeniden
    /// kurulup anahtar değişmiş olabilir. Yönetici sabah denetimini kapattıysa görev yine durur, bildirim sunucuya sorunca çıkmaz.
    /// </summary>
    public void Renew()
    {
        if (service.GetNotice() is not { Enabled: true } notice) return;
        applyTask(new ReminderSettings { Enabled = true, NoticeTimes = notice.AllTimes });
        var (key, times) = (service.GetNoticeKey(), ReminderSchedule.Text(notice.AllTimes));
        if (settings.NoticeKey == key && settings.NoticeTimes == times) return;
        (settings.NoticeKey, settings.NoticeTimes) = (key, times);
        settings.Save();
    }
}

/// <summary>Pencerelerin bu bilgisayarla ilgili ihtiyaçları. Demoda ve denemede hepsi boş olabilir.</summary>
/// <param name="ApplyTask">Tek bilgisayarlık kullanımda sabah denetiminin Windows görevi.</param>
/// <param name="Notice">Sunuculu kullanımda bu bilgisayarın bildirimi.</param>
/// <param name="AutoStart">Sunuculu kullanımda bilgisayarla birlikte açılma; doluysa giriş penceresi şifreyi kaydetmeyi de önerir.</param>
/// <param name="Tray">Sunuculu kullanımda saatin yanındaki simge; doluysa pencerenin çarpısı programı kapatmaz.</param>
public sealed record Shell(ClientSettings? Settings = null, Action<ReminderSettings>? ApplyTask = null, DesktopNotice? Notice = null, AutoStart? AutoStart = null, Tray? Tray = null);
