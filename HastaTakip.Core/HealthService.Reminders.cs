using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace HastaTakip.Core;

/// <summary>
/// Hatırlatma: maili sunucu (tek bilgisayarlık kullanımda Windows görevi) seçilen günlerde atar; bildirimi her bilgisayar seçilen saatlerde
/// sunucuya sorarak çıkarır. O sırada oturum açan kullanıcı yoktur, bu yüzden buradaki okuma ve gönderme kullanıcı istemez. Ayarları yalnız
/// yönetici değiştirir.
/// </summary>
public sealed partial class HealthService
{
    private const string AutomaticUser = "HastaTakip";
    private const string PasswordKey = "mail_password";
    private const string NoticeKey = "notice_key";

    public ReminderSettings Reminders => LoadReminders();

    public ReminderSettings GetReminders()
    {
        RequireAdmin();
        return LoadReminders();
    }

    public ReminderNotice GetNotice()
    {
        RequireUser();
        return ReadNotice();
    }

    /// <summary>Oturum açmamış bir bilgisayarın sorabilmesi için anahtar; yalnız sayıları açar. İlk isteyende oluşur.</summary>
    public string GetNoticeKey()
    {
        RequireUser();
        if (ReadSetting(NoticeKey) is { Length: > 0 } key) return key;
        key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        WriteSetting(NoticeKey, key);
        return key;
    }

    public ReminderNotice GetNotice(string key)
    {
        var expected = ReadSetting(NoticeKey);
        if (expected.Length == 0 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(expected)))
            throw new UserException("Bu bilgisayarın bildirim izni geçersiz. Programa bir kez girin; bildirim kendiliğinden yenilenir.");
        return ReadNotice();
    }

    private ReminderNotice ReadNotice()
    {
        var settings = LoadReminders();
        var digest = CollectReminders();
        return new(settings.Enabled, settings.NoticeTimes[0], [.. new[] { TodayAppointments() }.Where(x => x.Length > 0), .. digest.Lines], digest.OverduePeople > 0, settings.NoticeTimes);
    }

    public string LastReminderText => ReadSetting("last_check");

    /// <summary>Mail günü, saati geldi ve bugün daha gönderilmedi. Sunucu dakikada bir sorar.</summary>
    public bool IsReminderDue => Reminders is { Enabled: true, MailEnabled: true } s && s.MailDays.Contains(Today.DayOfWeek)
        && TimeOnly.FromDateTime(_now()) >= s.Time && ReadSetting("last_run") != Iso(Today);

    /// <summary>Bugün geciken ve yaklaşanlar.</summary>
    public ReminderDigest CollectReminders()
    {
        var open = ReadEmployees(includeLeft: false)
            .SelectMany(x => x.Exams.Where(e => e.State is ExamState.Overdue or ExamState.Soon)
                .Select(e => new ReminderItem(x.Employee.Id, x.Employee.FullName, x.Employee.DepartmentName, e.Type, e.Next!.Value, e.DaysLeft!.Value)))
            .ToList();
        return new(open, Rules.WarningDays);
    }

    /// <summary>Geciken ve yaklaşan bütün kontrolleri alıcılara mail atar. Gitmezse bir sonraki mail gününde yine bütün liste gider.</summary>
    /// <param name="retryDelay">Verilirse gitmeyen mail bu arayla iki kez daha denenir: ağ bir an kopmuş olabilir.</param>
    public async Task<ReminderResult> RunRemindersAsync(TimeSpan? retryDelay = null)
    {
        var digest = CollectReminders();
        var settings = Reminders;
        var error = "";
        var sent = false;
        if (settings is { Enabled: true, MailEnabled: true } && digest.Open.Count > 0)
        {
            for (var attempt = 0; attempt < (retryDelay is null ? 1 : 3) && !sent; attempt++)
            {
                if (attempt > 0) await Task.Delay(retryDelay!.Value);
                try
                {
                    await MailSender.SendAsync(settings, ReadPassword(), ReminderMail.Compose(digest, settings.OwnerName, Today));
                    sent = true;
                    error = "";
                }
                catch (UserException e) { error = e.Message; }
            }
        }

        _db.InTransaction(() =>
        {
            if (sent) LogAs(AutomaticUser, "Hatırlatma maili gönderildi", "", $"{settings.OwnerMail}: {digest.Open.Count} kontrol");
            else if (error.Length > 0) LogAs(AutomaticUser, "Hatırlatma maili gönderilemedi", "", error);

            var outcome = sent ? "mail gönderildi" : error.Length > 0 ? $"mail gönderilemedi. {error}"
                : settings.MailEnabled ? "geciken ya da yaklaşan kontrol yoktu, mail gerekmedi" : "mail kapalı";
            WriteSetting("last_run", Iso(Today));
            WriteSetting("last_check", $"{_now():dd.MM.yyyy HH:mm}, {outcome}");
        });
        return new(digest, sent, error);
    }

    /// <summary>Kayıtlı ayarlarla ve kayıtlı şifreyle bütün alıcılara, uydurma kişili örnek listeyle bir deneme maili atar.</summary>
    public async Task SendTestMailAsync()
    {
        RequireAdmin();
        var settings = Reminders;
        if (settings is not { Enabled: true, MailEnabled: true }) throw new UserException("Önce mail ayarlarını doldurup kaydedin.");
        await MailSender.SendAsync(settings, ReadPassword(), ReminderMail.Test(CurrentUser!.FullName, settings.OwnerName, Today, Rules.WarningDays));
        Log("Deneme maili gönderildi", "", settings.OwnerMail);
    }

    /// <param name="newPassword">Boşsa kayıtlı şifre değişmez.</param>
    public void SaveReminders(ReminderSettings input, string newPassword)
    {
        RequireAdmin();
        var recipients = MailList.Split(input.OwnerMail);
        var s = input with
        {
            OwnerName = input.OwnerName.Trim(), OwnerMail = string.Join(", ", recipients), Host = input.Host.Trim(), From = input.From.Trim(), User = input.User.Trim(),
            MailDays = [.. ReminderSchedule.Workdays.Where((input.MailDays ?? []).Contains)],
            NoticeTimes = [.. (input.NoticeTimes ?? []).Distinct().Order()],
        };
        if (s.Enabled && s.NoticeTimes.Count == 0) throw new UserException("En az bir bildirim saati yazın.");
        if (s.NoticeTimes.Count > ReminderSchedule.MaxNoticeTimes) throw new UserException($"En çok {ReminderSchedule.MaxNoticeTimes} bildirim saati yazılabilir.");
        if (s.MailEnabled)
        {
            if (!s.Enabled) throw new UserException("Mail gidebilmesi için hatırlatma açık olmalı.");
            if (s.MailDays.Count == 0) throw new UserException("Mailin gideceği en az bir gün seçin.");
            if (recipients.Count == 0) throw new UserException("Mail gidecek adresleri yazın. Birden çok adresi virgülle ayırın.");
            if (recipients.FirstOrDefault(x => !IsMail(x)) is { } wrong) throw new UserException($"Mail gidecek adreslerden birini denetleyin: {wrong}");
            if (recipients.Count > MailList.Max) throw new UserException($"En çok {MailList.Max} adres yazılabilir.");
            if (s.Host.Length == 0 || Uri.CheckHostName(s.Host) == UriHostNameType.Unknown) throw new UserException("Mail sunucusunun adresini denetleyin.");
            if (s.Port == 465) throw new UserException("465 portu desteklenmiyor. Sunucunun 587 portunu yazın.");
            if (s.Port is < 1 or > 65535) throw new UserException("Portu denetleyin. Çoğu sunucuda 587'dir.");
            if (!IsMail(s.From)) throw new UserException("Gönderen mail adresini denetleyin.");
            if (s.User.Length > 0 && !s.UseTls) throw new UserException("Şifreyle giriş için şifreli bağlantı açık olmalı; yoksa şifre ağda açık gider.");
            if (s.User.Length > 0 && newPassword.Length == 0 && ReadSetting(PasswordKey).Length == 0) throw new UserException("Mail şifresini yazın.");
        }

        _db.InTransaction(() =>
        {
            WriteSetting("reminder_enabled", s.Enabled ? "1" : "0");
            WriteSetting("reminder_time", s.Time.ToString("HH:mm", CultureInfo.InvariantCulture));
            if (s.NoticeTimes.Count > 0) WriteSetting("notice_times", ReminderSchedule.Text(s.NoticeTimes));
            if (s.MailDays.Count > 0) WriteSetting("mail_days", string.Join(",", s.MailDays.Select(d => (int)d)));
            WriteSetting("mail_enabled", s.MailEnabled ? "1" : "0");
            WriteSetting("mail_owner_name", s.OwnerName);
            WriteSetting("mail_owner", s.OwnerMail);
            WriteSetting("mail_host", s.Host);
            WriteSetting("mail_port", s.Port.ToString(CultureInfo.InvariantCulture));
            WriteSetting("mail_tls", s.UseTls ? "1" : "0");
            WriteSetting("mail_from", s.From);
            WriteSetting("mail_user", s.User);
            if (s.User.Length == 0) WriteSetting(PasswordKey, "");
            else if (newPassword.Length > 0) WriteSetting(PasswordKey, SecretBox.Protect(newPassword));
            Log("Hatırlatma ayarları değiştirildi", "",
                !s.Enabled ? "kapalı" : $"bildirim iş günleri {ReminderSchedule.Text(s.NoticeTimes)}; mail "
                    + (s.MailEnabled ? $"{ReminderSchedule.DayNames(s.MailDays)} {s.Time:HH:mm}, alıcılar: {s.OwnerMail}" : "kapalı")
                    + (newPassword.Length > 0 ? "; mail şifresi yenilendi" : ""));
        });
    }

    private ReminderSettings LoadReminders()
    {
        var all = _db.Query("SELECT key, value FROM setting", r => (r.Text(0), r.Text(1))).ToDictionary(x => x.Item1, x => x.Item2);
        string Get(string key, string fallback = "") => all.GetValueOrDefault(key, fallback);
        var defaults = new ReminderSettings();
        return new()
        {
            Enabled = Get("reminder_enabled") == "1",
            Time = TimeOnly.ParseExact(Get("reminder_time", "09:00"), "HH:mm", CultureInfo.InvariantCulture),
            NoticeTimes = Get("notice_times") is { Length: > 0 } times ? ReminderSchedule.ParseTimes(times) : defaults.NoticeTimes,
            MailDays = Get("mail_days") is { Length: > 0 } days
                ? [.. days.Split(',').Select(d => (DayOfWeek)int.Parse(d, CultureInfo.InvariantCulture))] : defaults.MailDays,
            MailEnabled = Get("mail_enabled") == "1", OwnerName = Get("mail_owner_name"), OwnerMail = Get("mail_owner"), Host = Get("mail_host"),
            Port = int.Parse(Get("mail_port", "587"), CultureInfo.InvariantCulture), UseTls = Get("mail_tls", "1") == "1",
            From = Get("mail_from"), User = Get("mail_user"), HasPassword = Get(PasswordKey).Length > 0,
        };
    }

    private string ReadPassword() => ReadSetting(PasswordKey) is { Length: > 0 } stored ? SecretBox.Unprotect(stored) : "";

    private string ReadSetting(string key) => _db.Query("SELECT value FROM setting WHERE key = ?", r => r.Text(0), key).FirstOrDefault() ?? "";

    private void WriteSetting(string key, string value) =>
        _db.Execute("INSERT INTO setting (key, value) VALUES (?, ?) ON CONFLICT (key) DO UPDATE SET value = excluded.value", key, value);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static bool IsMail(string value) => MailAddress.TryCreate(value, out var parsed) && parsed.Address == value && parsed.Host.Contains('.');
}
