using System.Globalization;
using System.Text.Json;

namespace HastaTakip.Core.Import;

/// <summary>İSG programından çıkarılan bir EK-2 formu; alanlar programın form anahtarlarıyla (<see cref="Ek2"/>).</summary>
/// <param name="Kind">İSG programındaki muayene türü: Periyodik, İşe giriş, İş değişikliği…</param>
/// <param name="SourceNo">İSG programındaki muayene numarası: aynı form ikinci kez aktarılmaz.</param>
public sealed record IsgForm(DateOnly Date, string Kind, long SourceNo, IReadOnlyDictionary<string, string> Values);

/// <param name="Row">Excel tablosundaki satırı.</param>
/// <param name="NationalId">Excel'de yoksa İSG programındaki kimlik no: programdaki boşsa yazılır.</param>
/// <param name="Name">Excel'deki adı; kimlik no tutmazsa programdaki kimlik nosuz kişi bu adla aranır.</param>
public sealed record IsgPerson(int Row, string NationalId, string Name, byte[]? Photo, IReadOnlyList<IsgForm> Forms)
{
    /// <summary>Önizlemeye giden kısa hâli: fotoğraf ve formların içi gönderilmez.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IsgKey Key => new(Row, NationalId, Name, Photo is { } p && p.Length <= HealthService.MaxPhotoBytes && HealthService.IsPhoto(p),
        [.. Forms.Select(f => f.Date)], [.. Forms.Select(f => f.SourceNo)]);
}

public sealed record IsgKey(int Row, string NationalId, string Name, bool HasPhoto, IReadOnlyList<DateOnly> FormDates, IReadOnlyList<long> SourceNos);

/// <param name="Later">Son muayene tarihi ilerleyecek kişi sayısı.</param>
/// <param name="Remarks">Bulunamayanlar (aktarılmaz) ve adıyla eşleşenler.</param>
public sealed record IsgPreview(int People, int Matched, int Forms, int Exams, int Photos, int NationalIds, int Later, IReadOnlyList<ImportRemark> Remarks);

public sealed record IsgResult(int People, int Forms, int Exams, int Photos, int NationalIds, int NotFound);

/// <summary>
/// İSG programının yedeğinden, HastaTakip'e aktarılan Excel tablosundaki kişiler için çıkarılan dosya (JSON): kişi başına kimlik no,
/// vesikalık ve EK-2 formları. Hekimin çalışma koşulları (gece, yüksekte çalışabilir…) ve "çalışamaz" kanaati formun
/// "Çalışma koşulları" alanına yazılır.
/// </summary>
public static class IsgFile
{
    public static IReadOnlyList<IsgPerson> Read(string path)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(File.ReadAllBytes(path)); }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new UserException("Dosya okunamadı. İSG programı aktarma dosyasını (.json) seçin.");
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("kisiler", out var list) || list.ValueKind != JsonValueKind.Array)
                throw new UserException("Bu dosya İSG programı aktarma dosyası değil.");
            var people = new List<IsgPerson>();
            foreach (var p in list.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object) continue;
                var forms = new List<IsgForm>();
                if (p.TryGetProperty("formlar", out var items) && items.ValueKind == JsonValueKind.Array)
                    foreach (var f in items.EnumerateArray())
                        if (f.ValueKind == JsonValueKind.Object && Form(f) is { } form) forms.Add(form);
                byte[]? photo = null;
                if (Text(p, "vesikalik_jpeg") is { Length: > 0 } encoded)
                    try { photo = Convert.FromBase64String(encoded); }
                    catch (FormatException) { }
                var row = p.TryGetProperty("excel_satir", out var r) && r.ValueKind == JsonValueKind.Number && r.TryGetInt32(out var n) ? n : 0;
                people.Add(new IsgPerson(row, Text(p, "kimlik_no").Trim().ToUpperInvariant(), Text(p, "ad_soyad").Trim(), photo, forms));
            }
            if (people.Count == 0) throw new UserException("Dosyada aktarılacak kişi yok.");
            return people;
        }
    }

    private static IsgForm? Form(JsonElement f)
    {
        if (!DateOnly.TryParseExact(Text(f, "tarih"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return null;
        var values = new Dictionary<string, string>();
        if (f.TryGetProperty("degerler", out var fields) && fields.ValueKind == JsonValueKind.Object)
            foreach (var field in fields.EnumerateObject())
                if (field.Value.ValueKind == JsonValueKind.String) values[field.Name] = field.Value.GetString()!;
        var conditions = new List<string>();
        if (TurkishText.Fold(Text(f, "kanaat")).Contains("calisamaz", StringComparison.Ordinal)) conditions.Add("Kanaat: çalışamaz");
        if (f.TryGetProperty("kisitlar", out var limits) && limits.ValueKind == JsonValueKind.Array)
            conditions.AddRange(limits.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString()!.Trim().TrimEnd('.').Trim()).Where(x => x.Length > 0));
        if (conditions.Count > 0) values[Ek2.Conditions] = string.Join(", ", conditions.Distinct());
        var source = f.TryGetProperty("isg_no", out var no) && no.ValueKind == JsonValueKind.Number && no.TryGetInt64(out var number) ? number : 0;
        return new IsgForm(date, Text(f, "tur").Trim(), source, values);
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
}
