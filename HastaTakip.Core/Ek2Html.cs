using System.Globalization;
using System.Text;

namespace HastaTakip.Core;

/// <summary>
/// Formun basılacak hâli: EK-2'nin kâğıttaki düzeni, A4 iki sayfa. Tarayıcı bu sayfayı PDF'e çevirir. Değerler kodlanarak yazılır,
/// formdaki bir yazı sayfanın düzenini bozamaz.
/// </summary>
public static class Ek2Html
{
    private const string Style =
        """
        @page { size: A4; margin: 9mm 12mm; }
        * { box-sizing: border-box; }
        body { margin: 0; padding: 0 1.2pt; font: 8.4pt/1.15 Arial, sans-serif; color: #000; }
        h1 { margin: 0 0 2.5mm; text-align: center; font-size: 10.5pt; }
        table { width: 100%; border-collapse: collapse; table-layout: fixed; }
        table.t { margin-top: -0.8pt; }
        td { border: 0.8pt solid #000; padding: 0 1.6mm; height: 4.7mm; vertical-align: middle; overflow-wrap: anywhere; }
        .sec { font: bold 9.4pt "Times New Roman", serif; }
        .sec2 { font-weight: bold; font-size: 9pt; }
        .c { text-align: center; }
        td.c { padding: 0 0.4mm; }
        .r { text-align: right; padding-right: 2mm; }
        .foto { padding: 1.5mm; vertical-align: top; }
        .foto div { border: 0.8pt dotted #000; height: 30mm; }
        .foto img { display: block; height: 100%; max-width: 100%; margin: 0 auto; object-fit: contain; }
        .beyan { padding: 1.2mm 1.6mm 1mm; height: 19mm; vertical-align: top; }
        .beyan p { margin: 0; }
        .imza { display: grid; grid-template-columns: 42% 25% 33%; margin-top: 1.5mm; }
        .imza span { text-align: center; }
        .imza span:first-child { grid-column: 2; }
        .bas td { height: 8mm; }
        .asi { padding: 1mm 1.6mm 1.2mm; }
        .asi td { border: none; padding: 0; height: 5.4mm; }
        .ad { display: inline-block; border: 0.8pt solid #000; padding: 0.3mm 1.4mm; width: 28mm; }
        .box { display: inline-block; position: relative; width: 3.4mm; height: 3.4mm; border: 0.8pt solid #000; vertical-align: -0.8mm; margin-left: 1.5mm; }
        .box.on::after { content: "X"; position: absolute; inset: 0; font: bold 7pt/3.2mm Arial, sans-serif; text-align: center; }
        .soy td { height: 13mm; vertical-align: top; padding-top: 0.6mm; }
        .soy b { display: block; font-weight: normal; margin-bottom: 0.6mm; }
        .dot span { display: inline-block; }
        .dot span:nth-child(1) { width: 16%; }
        .dot span:nth-child(2), .dot span:nth-child(3) { width: 30%; }
        .p2 { break-before: page; }
        .p2 > table.t:first-child { margin-top: 0; }
        .sonuc { margin: 2.5mm 0 0; font-weight: bold; }
        .sonuc + .sonuc { margin-top: 5mm; }
        .hekim { margin: 9mm 6mm 0 auto; width: 60mm; text-align: center; font: 10pt/1.6 "Times New Roman", serif; }
        .ozet .sonuc { margin-top: 4mm; font-weight: normal; }
        .ozet .sonuc + .sonuc { margin-top: 5mm; }
        .ozet .hekim { margin: 14mm auto 0 10mm; }
        """;

    /// <summary>Vesikalık sayfanın içine gömülür; başka yerden dosya istenmez.</summary>
    private static string Photo(byte[]? photo) => photo is { Length: > 0 } && HealthService.IsPhoto(photo)
        ? $"<img src=\"data:image/{(photo[0] == 0xFF ? "jpeg" : "png")};base64,{Convert.ToBase64String(photo)}\" alt=\"\">"
        : "";

    /// <param name="photo">Çalışanın vesikalığı (JPEG ya da PNG); formun sağ üstündeki fotoğraf yerine basılır.</param>
    public static string Render(MedicalForm form, byte[]? photo = null)
    {
        var html = new StringBuilder();
        string V(string key) => Encode(form[key]);
        string Upper(string key) => Encode(form[key].ToUpper(TurkishText.Culture));
        void Rows(IEnumerable<(string Label, string Value)> rows)
        {
            foreach (var (label, value) in rows) html.Append($"<tr><td>{Encode(label)}</td><td>{value}</td></tr>");
        }

        Head(html, form, photo, $"EK-2 {Upper(Ek2.Name)}", "", "İŞE GİRİŞ - PERİYODİK MUAYENE FORMU ( EK-2 )");

        // Özgeçmiş ve bağışıklama
        html.Append("<table class=\"t\"><colgroup><col style=\"width:25%\"><col></colgroup><tr><td colspan=\"2\" class=\"sec\">ÖZGEÇMİŞİ</td></tr>");
        Rows(Ek2.Background.Select(f => (f.Label, V(f.Key))));
        html.Append("<tr><td colspan=\"2\" class=\"sec\">Bağışıklama</td></tr><tr><td colspan=\"2\" class=\"asi\"><table>");
        html.Append("<colgroup><col style=\"width:20%\"><col style=\"width:13%\"><col style=\"width:17%\"><col style=\"width:20%\"><col style=\"width:13%\"><col style=\"width:17%\"></colgroup>");
        string Vaccine(FormField f) => $"<td><span class=\"ad\">- {Encode(f.Label)}</span></td><td>Var{Box(form[f.Key] == Ek2.Have)}</td><td>Yok{Box(form[f.Key] == Ek2.HaveNot)}</td>";
        for (var i = 0; i < 3; i++) html.Append($"<tr>{Vaccine(Ek2.Vaccines[i])}{Vaccine(Ek2.Vaccines[i + 3])}</tr>");
        html.Append("</table></td></tr></table>");

        html.Append("<table class=\"t\"><tr><td colspan=\"4\" class=\"sec\">SOYGEÇMİŞİ</td></tr><tr class=\"soy\">");
        foreach (var f in Ek2.Family) html.Append($"<td><b>{Encode(f.Label)}</b>{V(f.Key)}</td>");
        html.Append("</tr></table>");

        // Anamnez: 1. sayfada 1. ve 2. sorunun ilk beş maddesi, kalanı 2. sayfada (kâğıttaki gibi).
        const string AnswerColumns = "<colgroup><col style=\"width:63%\"><col style=\"width:5.5%\"><col style=\"width:5.5%\"><col></colgroup>";
        void Title(string text) => html.Append($"<tr><td>{Encode(text)}</td><td></td><td></td><td></td></tr>");
        void Answer(FormField f, string? label = null)
        {
            var answer = form[f.Key];
            html.Append($"<tr><td>{Encode(label ?? "- " + f.Label)}</td><td class=\"c\">{(answer == Ek2.No ? "X" : "")}</td><td class=\"c\">{(answer == Ek2.Yes ? "X" : "")}</td><td>{V(f.NoteKey)}</td></tr>");
        }
        void Dots(string first, IEnumerable<(FormField Field, string Dots)> parts)
        {
            var cells = parts.Select(p => form[p.Field.Key] is { Length: > 0 } value ? $"<b>{Encode(value)}</b> {Encode(p.Field.Label)}" : p.Dots + Encode(p.Field.Label)).ToList();
            while (cells.Count < 3) cells.Add("");
            html.Append($"<tr><td><span class=\"dot\"><span>{first}</span>{string.Concat(cells.Select(c => $"<span>{c}</span>"))}</span></td><td></td><td></td><td></td></tr>");
        }

        html.Append($"<table class=\"t\">{AnswerColumns}<tr><td class=\"sec\">TIBBİ ANAMNEZ</td><td class=\"c\">Hayır</td><td class=\"c\">Evet</td><td class=\"c\">Açıklama</td></tr>");
        Title(Ek2.ComplaintsTitle);
        foreach (var f in Ek2.Complaints) Answer(f);
        Title(Ek2.DiseasesTitle);
        foreach (var f in Ek2.Diseases.Take(5)) Answer(f);
        html.Append("</table>");

        html.Append($"<div class=\"p2\"><table class=\"t\">{AnswerColumns}");
        foreach (var f in Ek2.Diseases.Skip(5)) Answer(f);
        foreach (var f in Ek2.Questions)
        {
            Answer(f, f.Label);
            if (f.Key == Ek2.Smoking)
            {
                Dots("Bırakmış", Ek2.SmokingQuit.Zip<FormField, string>([".......", "..........", "........"]));
                Dots("Evet", Ek2.SmokingNow.Zip<FormField, string>([".......", ".........."]));
            }
            else if (f.Key == Ek2.Alcohol)
            {
                Dots("Bırakmış", Ek2.AlcoholQuit.Zip<FormField, string>(["...........", "...........", "............"]));
                Dots("Evet", Ek2.AlcoholNow.Zip<FormField, string>(["...........", "..........."]));
            }
        }
        html.Append("</table>");

        html.Append("<table class=\"t\"><colgroup><col style=\"width:45%\"><col></colgroup><tr><td colspan=\"2\" class=\"sec2\">FİZİK MUAYENE SONUÇLARI</td></tr>");
        Rows(Ek2.Physical.Concat(Ek2.Vitals).Select(f => (f.Label, V(f.Key))));
        html.Append("</table>");

        html.Append("<table class=\"t\"><colgroup><col style=\"width:26%\"><col></colgroup><tr><td colspan=\"2\" class=\"sec2\">LABORATUVAR BULGULARI</td></tr>");
        Rows(Ek2.Lab.Select(f => (f.Label, V(f.Key))));
        html.Append("</table>");

        Result(html, form, "İmza");
        html.Append("</div></body></html>");
        return html.ToString();
    }

    /// <summary>
    /// Özet: kâğıttaki özet sayfası gibi tek sayfa. İşyeri, vesikalık, beyan, çalışanın bilgileri ve önceki işleri; sonra hekimin kararı ve imzası.
    /// Anamnez, fizik muayene ve laboratuvar yazılmaz.
    /// </summary>
    public static string RenderSummary(MedicalForm form, byte[]? photo = null)
    {
        var html = new StringBuilder();
        Head(html, form, photo, $"EK-2 özet {Encode(form[Ek2.Name].ToUpper(TurkishText.Culture))}", " class=\"ozet\"", "İŞE GİRİŞ / PERİYODİK MUAYENE FORMU ( EK-2 )");
        Result(html, form, "İMZA");
        html.Append("</body></html>");
        return html.ToString();
    }

    /// <summary>Formun ve özetin ortak başı: işyeri ve vesikalık, beyan, çalışanın bilgileri, önceki işleri.</summary>
    private static void Head(StringBuilder html, MedicalForm form, byte[]? photo, string title, string bodyClass, string heading)
    {
        string V(string key) => Encode(form[key]);
        string Upper(string key) => Encode(form[key].ToUpper(TurkishText.Culture));
        void Rows(IEnumerable<(string Label, string Value)> rows)
        {
            foreach (var (label, value) in rows) html.Append($"<tr><td>{Encode(label)}</td><td>{value}</td></tr>");
        }

        html.Append($"<!DOCTYPE html><html lang=\"tr\"><head><meta charset=\"utf-8\"><title>{title}</title><style>{Style}</style></head><body{bodyClass}>");
        html.Append($"<h1>{heading}</h1>");

        // İşyeri
        html.Append("<table class=\"t\"><colgroup><col style=\"width:18%\"><col style=\"width:63%\"><col style=\"width:19%\"></colgroup>");
        html.Append($"<tr><td colspan=\"2\" class=\"sec\">İŞYERİNİN</td><td rowspan=\"7\" class=\"foto\"><div>{Photo(photo)}</div></td></tr>");
        Rows(Ek2.Workplace.Select(f => (f.Label, V(f.Key))));
        html.Append("</table>");

        html.Append("<table class=\"t\"><tr><td class=\"beyan\"><p>İşe giriş/periyodik muayene olmayı kabul ettiğimi ve muayene sırasında verdiğim bilgilerin doğru ve eksiksiz olduğunu beyan ederim.<br>Bayılma , sara hastalığım yoktur.</p>");
        html.Append($"<div class=\"imza\"><span>Çalışanın Adı Soyadı<br>{Upper(Ek2.Name)}</span><span>İMZA</span></div></td></tr></table>");

        // Çalışan
        html.Append("<table class=\"t\"><colgroup><col style=\"width:25%\"><col style=\"width:44%\"><col style=\"width:16%\"><col style=\"width:15%\"></colgroup>");
        html.Append("<tr><td colspan=\"4\" class=\"sec\">ÇALIŞANIN</td></tr>");
        void Wide(string label, string value) => html.Append($"<tr><td>{Encode(label)}</td><td colspan=\"3\">{value}</td></tr>");
        Wide("Adı ve Soyadı:", Upper(Ek2.Name));
        // Yurt dışından gelen çalışanda pasaport ya da yabancı kimlik no: başlık ona göre.
        Wide(form[Ek2.NationalId].Length == 0 || NationalId.IsValid(form[Ek2.NationalId]) ? "T.C.Kimlik No:" : "Kimlik No:", V(Ek2.NationalId));
        Wide("Doğum Yeri ve Tarihi:", V("dogum"));
        Wide("Cinsiyeti", Upper(Ek2.Gender));
        Wide("Eğitim durumu", V("egitim"));
        html.Append($"<tr><td>Medeni durumu</td><td>{V("medeni")}</td><td>Çocuk Sayısı:</td><td>{V("cocuk")}</td></tr>");
        Wide("Ev Adresi", V("adres"));
        Wide("Tel No", V("tel"));
        Wide("Mesleği", V("meslek"));
        Wide("Yaptığı iş", V("yaptigi_is"));
        Wide("Çalıştığı bölüm", Upper(Ek2.Department));
        html.Append("</table>");

        html.Append("<table class=\"t\"><colgroup><col style=\"width:24%\"><col style=\"width:20%\"><col style=\"width:32%\"><col style=\"width:24%\"></colgroup>");
        html.Append("<tr class=\"bas\"><td>Daha önce çalıştığı yerler<br><i>(Bugünden geçmişe doğru)</i></td><td class=\"c\">İşkolu</td><td class=\"c\">Yaptığı iş</td><td class=\"c\">Giriş-çıkış tarihi</td></tr>");
        for (var i = 0; i < Ek2.PastJobs.Length; i++)
            html.Append($"<tr><td class=\"r\">{i + 1}.</td>{string.Concat(Ek2.PastJobs[i].Select(f => $"<td>{V(f.Key)}</td>"))}</tr>");
        html.Append("</table>");

    }

    /// <summary>Hekimin kararı: hangi işte elverişli, varsa şartı; altında tarih, imza ve hekimin adı.</summary>
    private static void Result(StringBuilder html, MedicalForm form, string sign)
    {
        const string Blank = "................................................................";
        // "Çalışmaya devam edemez" seçildiyse formda aynı anda "elverişlidir" yazmasın.
        var unfit = WorkConditions.IsUnfit(form[Ek2.Conditions]);
        var fit = unfit ? "(-)" : form[Ek2.FitFor].Length > 0 ? Encode(form[Ek2.FitFor].ToUpper(TurkishText.Culture)) : Blank;
        html.Append($"<p class=\"sonuc\">1- {fit} işinde bedenen ve ruhen çalışmaya elverişlidir.</p>");
        html.Append($"<p class=\"sonuc\">2- {(!unfit && form[Ek2.FitIf].Length > 0 ? Encode(form[Ek2.FitIf]) : "(-)")} şartıyla çalışmaya elverişlidir.</p>");
        if (form[Ek2.Conditions].Length > 0) html.Append($"<p class=\"sonuc\">Çalışma koşulları: {Encode(form[Ek2.Conditions])}</p>");
        var doctor = form[Ek2.Doctor].Length > 0 ? Encode(form[Ek2.Doctor].ToUpper(TurkishText.Culture)) : "....................................";
        html.Append($"<div class=\"hekim\">{form.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}<br>{sign}<br>{doctor}<br>İş Yeri Hekimi</div>");
    }

    private static string Box(bool on) => on ? "<i class=\"box on\"></i>" : "<i class=\"box\"></i>";
    /// <summary>Yalnız HTML'in özel işaretleri kodlanır; Türkçe harfler olduğu gibi kalır (sayfa UTF-8).</summary>
    private static string Encode(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
