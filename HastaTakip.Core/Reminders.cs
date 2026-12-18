using System.Globalization;
using System.Net;
using System.Text;

namespace HastaTakip.Core;

public sealed record ReminderItem(long EmployeeId, string Name, string Department, ExamType Type, DateOnly Due, int DaysLeft)
{
    public string LeftText => DaysLeft switch
    {
        0 => "bugün",
        < 0 => $"{-DaysLeft} gün geçti",
        _ => $"{DaysLeft} gün kaldı",
    };
}

/// <param name="Open">Bugün geciken ve yaklaşan bütün kontroller; mail hepsini yazar.</param>
public sealed record ReminderDigest(IReadOnlyList<ReminderItem> Open, int WarningDays)
{
    public int OverduePeople => Open.Where(x => x.DaysLeft < 0).Select(x => x.EmployeeId).Distinct().Count();
    public int SoonPeople => Open.Where(x => x.DaysLeft >= 0).Select(x => x.EmployeeId).Distinct().Count();

    /// <summary>Masaüstü bildirimi: ekranı başkası da görebilir, o yüzden yalnız sayı. Adlar alıcıların mailinde ve programda.</summary>
    public IReadOnlyList<string> Lines =>
    [
        .. OverduePeople > 0 ? [$"{OverduePeople} kişinin kontrolü gecikti"] : Array.Empty<string>(),
        .. SoonPeople > 0 ? [$"{SoonPeople} kişinin kontrolü {WarningDays} gün içinde dolacak"] : Array.Empty<string>(),
    ];
}

/// <summary>
/// Hatırlatma: iş günlerinde <see cref="NoticeTimes"/> saatlerinde masaüstü bildirimi, <see cref="MailDays"/> günlerinde <see cref="Time"/> saatinde
/// mail. Varsayılanlar kullanıcının 16.12.2026'daki isteğidir.
/// </summary>
public sealed record ReminderSettings
{
    public bool Enabled { get; init; }
    /// <summary>Mailin saati. Ad eski kalmıştır: önceden bildirim de bu saatteydi.</summary>
    public TimeOnly Time { get; init; } = new(9, 0);
    public IReadOnlyList<DayOfWeek> MailDays { get; init; } = [DayOfWeek.Monday, DayOfWeek.Wednesday];
    public IReadOnlyList<TimeOnly> NoticeTimes { get; init; } = [new(9, 0), new(10, 0), new(14, 0), new(15, 0)];
    public bool MailEnabled { get; init; }
    /// <summary>Mailin başındaki hitap; boş olabilir.</summary>
    public string OwnerName { get; init; } = "";
    /// <summary>Mail gidecek adresler, virgülle ayrılmış. Ad eski kalmıştır: önceden tek alıcı vardı.</summary>
    public string OwnerMail { get; init; } = "";
    public string Host { get; init; } = "";
    public int Port { get; init; } = 587;
    public bool UseTls { get; init; } = true;
    public string From { get; init; } = "";
    public string User { get; init; } = "";
    public bool HasPassword { get; init; }
}

public static class MailList
{
    public const int Max = 20;

    /// <summary>Virgül, noktalı virgül ya da boşlukla ayrılmış adresler; aynı adres bir kez.</summary>
    public static IReadOnlyList<string> Split(string text) =>
        [.. text.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
}

/// <summary>Bildirim ve mail saatleri. Hafta sonu hiçbir şey çıkmaz.</summary>
public static partial class ReminderSchedule
{
    public const int MaxNoticeTimes = 8;

    public static IReadOnlyList<DayOfWeek> Workdays { get; } = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    public static bool IsWorkday(DateTime when) => Workdays.Contains(when.DayOfWeek);

    /// <summary>Bugün şimdiye dek gelmiş son bildirim saati; iş günü değilse ya da ilk saat gelmediyse null.</summary>
    public static DateTime? NoticeSlot(IReadOnlyList<TimeOnly> times, DateTime now)
    {
        if (!IsWorkday(now)) return null;
        var passed = times.Where(t => t <= TimeOnly.FromDateTime(now)).ToList();
        return passed.Count == 0 ? null : now.Date.Add(passed.Max().ToTimeSpan());
    }

    /// <summary>Gelmiş son saatin bildirimi bu bilgisayarda daha gösterilmediyse true. Kaçan saat (bilgisayar kapalıydı) açılınca bir kez gösterilir.</summary>
    public static bool NoticeDue(IReadOnlyList<TimeOnly> times, DateTime? lastShown, DateTime now) =>
        NoticeSlot(times, now) is { } slot && (lastShown is null || lastShown < slot);

    /// <summary>"09:00, 10:00, 14", "9.30" gibi yazılan saatler; sıralı, her biri bir kez.</summary>
    public static IReadOnlyList<TimeOnly> ParseTimes(string text)
    {
        var times = new List<TimeOnly>();
        foreach (var part in text.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = TimePattern().Match(part);
            var hour = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
            var minute = m.Success && m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
            if (hour is < 0 or > 23 || minute > 59)
                throw new UserException($"Bildirim saatini anlayamadım: \"{part}\". 09:00 gibi yazın, birden çoksa virgülle ayırın.");
            times.Add(new TimeOnly(hour, minute));
        }
        return [.. times.Distinct().Order()];
    }

    public static string Text(IEnumerable<TimeOnly> times) => string.Join(", ", times.Select(t => t.ToString("HH:mm", CultureInfo.InvariantCulture)));

    public static string DayNames(IEnumerable<DayOfWeek> days) =>
        string.Join(", ", Workdays.Where(days.Contains).Select(d => TurkishText.Culture.DateTimeFormat.GetDayName(d)));

    [System.Text.RegularExpressions.GeneratedRegex(@"^(\d{1,2})(?:[:.](\d{2}))?$")]
    private static partial System.Text.RegularExpressions.Regex TimePattern();
}

/// <param name="MailError">Mail gitmediyse nedeni; gittiyse ya da gerekmediyse boş.</param>
public sealed record ReminderResult(ReminderDigest Digest, bool MailSent, string MailError);

public sealed record MailText(string Subject, string Plain, string Html);

/// <summary>Alıcılara giden yazı: ad, bölüm, kontrol, tarih ve kalan gün. TC no, açıklama ve engel durumu bilerek yazılmaz.</summary>
public static class ReminderMail
{
    /// <summary>Kişi kişi yazar: bir çalışanın birkaç kontrolü varsa tek satırda alt alta.</summary>
    public static MailText Compose(ReminderDigest digest, string ownerName, DateOnly today)
    {
        var late = People(digest.Open.Where(x => x.DaysLeft < 0));
        var soon = People(digest.Open.Where(x => x.DaysLeft >= 0));
        // Konu satırı bildirimlerde ve listelerde açıkta görünür: ad yazılmaz.
        var counts = string.Join(", ", new[]
        {
            late.Count > 0 ? $"{late.Count} kişinin kontrolü gecikti" : "", soon.Count > 0 ? $"{soon.Count} kişinin kontrolü yaklaşıyor" : "",
        }.Where(x => x.Length > 0));
        var hello = ownerName.Length > 0 ? $"Merhaba {ownerName}," : "Merhaba,";
        const string intro = "Kontrol süresi geçmiş ve yaklaşan çalışanların güncel listesi aşağıdadır.";
        var end = $"Ayrıntılar HastaTakip'te, Takip sayfasındadır. Bu mail HastaTakip'ten {Date(today)} günü kendiliğinden gönderildi. "
            + "Kişisel sağlık bilgisi içerir, başkasına iletmeyin.";

        var plain = new StringBuilder().AppendLine(hello).AppendLine().AppendLine(intro);
        var html = new StringBuilder("<div style=\"font-family:'Segoe UI',Arial,sans-serif;font-size:14px;color:#231820\">")
            .Append($"<p>{E(hello)}</p><p>{E(intro)}</p>");
        Section("Kontrol süresi geçmiş çalışanlar", "Aşağıdaki çalışanların kontrol süresi geçmiştir. Kontrollerin en kısa sürede yapılması gerekir.",
            "#B3201C", late);
        Section("Kontrol süresi yaklaşan çalışanlar", "Aşağıdaki çalışanların kontrol süresi yaklaşmaktadır.", "#AD5200", soon);
        plain.AppendLine().AppendLine(end);
        html.Append($"<p style=\"margin-top:22px;font-size:12px;color:#594B55\">{E(end)}</p></div>");
        return new($"HastaTakip: {counts}", plain.ToString(), html.ToString());

        void Section(string title, string sentence, string color, List<List<ReminderItem>> people)
        {
            if (people.Count == 0) return;
            plain.AppendLine().AppendLine($"{title} ({people.Count} kişi)").AppendLine(sentence);
            html.Append($"<p style=\"margin:22px 0 4px;font-size:16px;font-weight:bold;color:{color}\">{title} ({people.Count} kişi)</p>")
                .Append($"<p style=\"margin:0 0 8px\">{E(sentence)}</p>")
                .Append("<table cellspacing=\"0\" style=\"border-collapse:collapse;font-size:14px\"><tr style=\"background:#F3E4EC;text-align:left\">");
            foreach (var header in new[] { "Çalışan", "Bölüm", "Kontrol" }) html.Append($"<th style=\"padding:7px 14px\">{header}</th>");
            html.Append("</tr>");
            foreach (var person in people)
            {
                var who = person[0];
                plain.AppendLine($"- {who.Name} ({who.Department}): " + string.Join("; ", person.Select(x => $"{Labels.Of(x.Type)} {Date(x.Due)}, {x.LeftText}")));
                html.Append("<tr>").Append(Cell($"<b>{E(who.Name)}</b>")).Append(Cell(E(who.Department)))
                    .Append(Cell(string.Join("<br>", person.Select(x => $"{E(Labels.Of(x.Type))}: {Date(x.Due)}, <b style=\"color:{color}\">{x.LeftText}</b>"))))
                    .Append("</tr>");
            }
            html.Append("</table>");
        }
        // En çok geçen ya da en yakın olan başta; kişinin kontrolleri de öyle sıralı.
        static List<List<ReminderItem>> People(IEnumerable<ReminderItem> items) =>
        [
            .. items.GroupBy(x => x.EmployeeId).Select(g => g.OrderBy(x => x.DaysLeft).ToList())
                .OrderBy(g => g[0].DaysLeft).ThenBy(g => g[0].Name, TurkishText.Comparer),
        ];
        static string Cell(string content) => $"<td style=\"padding:7px 14px;border-bottom:1px solid #E8E1E5;vertical-align:top\">{content}</td>";
        static string E(string text) => WebUtility.HtmlEncode(text);
        static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Ayarların denemesi: asıl mailin görünüşü, uydurma kişilerle. Programdaki hiçbir çalışanın bilgisi girmez.
    /// </summary>
    /// <param name="senderName">Düğmeye basan kullanıcı.</param>
    public static MailText Test(string senderName, string ownerName, DateOnly today, int warningDays)
    {
        var id = 0;
        ReminderItem Item(string name, string department, ExamType type, int daysLeft) => new(--id, name, department, type, today.AddDays(daysLeft), daysLeft);
        // Aynı kişinin iki kontrolü aynı numarayla: mailde tek satırda görünsün.
        ReminderItem Again(ReminderItem first, ExamType type, int daysLeft) => first with { Type = type, Due = today.AddDays(daysLeft), DaysLeft = daysLeft };
        var mehmet = Item("Mehmet Deneme", "Kesim", ExamType.ChestXray, -21);
        ReminderItem[] sample =
        [
            Item("Ayşe Hayali", "Montaj", ExamType.General, -44), mehmet, Again(mehmet, ExamType.Hearing, -6), Item("Elif Sahte", "Sevkiyat", ExamType.Vision, -9),
            Item("Zeynep Uydurma", "Bilgi İşlem", ExamType.ChestXray, 0), Item("Okan Taslak", "Kalite Güvence", ExamType.General, 3),
            Item("Selin Numune", "Muhasebe", ExamType.Vision, 12),
        ];
        var mail = Compose(new ReminderDigest(sample, warningDays), ownerName, today);
        var line1 = $"Bu mail HastaTakip programından {(senderName.Length > 0 ? senderName : "yönetici")} tarafından test amaçlı gönderilmiştir.";
        const string line2 = "Aşağıdaki çalışanlar örnektir: uydurma kişilerdir, gerçek çalışanlarımız değildir. Asıl mail ayarlardaki günlerde bu görünüşte gelir.";
        var note = "<div style=\"font-family:'Segoe UI',Arial,sans-serif;font-size:14px;color:#231820;background:#FFF4D6;border:1px solid #E8C770;padding:10px 14px;margin-bottom:16px\">"
            + $"<b>{WebUtility.HtmlEncode(line1)}</b><br>{WebUtility.HtmlEncode(line2)}</div>";
        return new("HastaTakip: test maili (örnek liste)", $"{line1}\n{line2}\n\n{mail.Plain}", note + mail.Html);
    }
}
