using System.Text.Json;
using HastaTakip.Core;
using HastaTakip.Core.Import;

/// <summary>İSG programı aktarma dosyasının okunması ve aktarılması; uydurma kişilerle.</summary>
internal static class IsgChecks
{
    public static readonly byte[] PhotoA = [0xFF, 0xD8, 0xFF, 0xE0, .. Enumerable.Repeat((byte)1, 200)];
    public static readonly byte[] PhotoB = [0x89, 0x50, 0x4E, 0x47, .. Enumerable.Repeat((byte)2, 200)];

    /// <summary>Aktarma dosyası, çıkarma aracının yazdığı biçimde.</summary>
    public static string WriteFile(string folder, params object[] people)
    {
        var path = Path.Combine(folder, $"isg-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { kaynak = "deneme", kisiler = people }));
        return path;
    }

    public static object Person(int row, string id, string name, byte[]? photo, params object[] forms) =>
        new { excel_satir = row, kimlik_no = id, ad_soyad = name, vesikalik_jpeg = photo is null ? null : Convert.ToBase64String(photo), formlar = forms };

    public static object Form(DateOnly date, string kind, long no, Dictionary<string, string>? values = null, string[]? limits = null, string verdict = "") =>
        new { tarih = date.ToString("yyyy-MM-dd"), tur = kind, isg_no = no, kanaat = verdict, kisitlar = limits ?? [], degerler = values ?? new Dictionary<string, string> { ["an_sigara"] = "Hayır" } };

    public static void Run(Action<string, bool> check, Action<string, string, Action> refuses, Func<int, string> newId)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "HastaTakip-Isg-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            using var s = HealthService.Open(Path.Combine(folder, "veri"));
            s.CreateFirstUser("deneme", "Deneme", "deneme-sifresi");
            var today = s.Today;
            var montaj = s.GetDepartments().First(d => d.Name == "Montaj").Id;
            long Add(string first, string last, string id, DateOnly? general = null) => s.SaveEmployee(
                new Employee { FirstName = first, LastName = last, NationalId = id, Gender = Gender.Female, Collar = Collar.Blue, DepartmentId = montaj },
                general is { } g ? new Dictionary<ExamType, DateOnly> { [ExamType.General] = g } : null);
            var ayse = Add("Ayşe", "Örnekçi", newId(800), today.AddDays(-100));
            var ali = Add("Ali", "Adsız", "");
            Add("Can", "Aynı", "");
            s.SaveEmployee(new Employee { FirstName = "Can", LastName = "Aynı", NationalId = "", Gender = Gender.Male, Collar = Collar.Blue, DepartmentId = montaj });
            var ece = Add("Ece", "Fotolu", newId(802));
            s.SetPhoto(ece, PhotoB);
            s.SaveForm(new MedicalForm(0, ece, today.AddDays(-50), new Dictionary<string, string> { ["an_sigara"] = "Evet" }));

            var file = WriteFile(folder,
                Person(6, newId(800), "Ayşe Örnekçi", PhotoA,
                    Form(today.AddDays(-100), "Periyodik", 11,
                        new() { ["an_sigara"] = "Evet", ["sigara_yil"] = "12", ["fm_boy"] = "170", ["sonuc_is"] = "MONTAJ", ["dogum"] = "Merkez / 01.01.1990", ["bilinmeyen"] = "x" },
                        ["GECE ÇALIŞABİLİR.", "YÜKSEKTE ÇALIŞAMAZ"]),
                    Form(today.AddDays(-500), "İşe giriş", 12),
                    Form(today.AddDays(-30), "İş değişikliği", 13, verdict: "Çalışamaz"),
                    Form(today.AddDays(5), "Periyodik", 14)),
                Person(7, newId(801), "Ali Adsız", null, Form(today.AddDays(-200), "Periyodik", 21)),
                Person(8, newId(803), "Can Aynı", null, Form(today.AddDays(-20), "Periyodik", 31)),
                Person(9, newId(802), "Ece Fotolu", PhotoA, Form(today.AddDays(-50), "Periyodik", 41)),
                Person(10, newId(804), "Yok Kişi", null, Form(today.AddDays(-20), "Periyodik", 51)));
            var people = IsgFile.Read(file);
            check("İSG programı dosyası okundu", people.Count == 5 && people[0].Photo is { Length: 204 } && people[0].Forms[0].Values[Ek2.Conditions] == "GECE ÇALIŞABİLİR, YÜKSEKTE ÇALIŞAMAZ"
                && people[0].Forms[2].Values[Ek2.Conditions] == "Kanaat: çalışamaz");

            var preview = s.PreviewIsg([.. people.Select(p => p.Key)]);
            check($"İSG programı önizlemesi ({preview.Matched} kişi, {preview.Forms} form, {preview.Exams} muayene, {preview.Photos} foto, {preview.NationalIds} kimlik, {preview.Later} ilerler)",
                preview is { People: 5, Matched: 3, Forms: 4, Exams: 4, Photos: 1, NationalIds: 1, Later: 3 } && preview.Remarks.Count == 3
                && preview.Remarks.Count(r => r.Left) == 2 && preview.Remarks.Single(r => !r.Left).Row == 7);
            check("önizleme bir şey yazmaz", s.GetForms(ayse).Count == 0 && s.GetPhoto(ayse) is null && s.GetEmployee(ali).Employee.NationalId == "");

            var first = s.ImportIsg([.. people.Take(2)], backup: true);
            var rest = s.ImportIsg([.. people.Skip(2)], backup: false);
            check("İSG programı parça parça aktarıldı", first is { People: 2, Forms: 4, Exams: 3, Photos: 1, NationalIds: 1, NotFound: 0 }
                && rest is { People: 1, Forms: 0, Exams: 1, Photos: 0, NotFound: 2 });
            check("aktarmadan önce yedek", Directory.GetFiles(folder, "isg-oncesi-*.db", SearchOption.AllDirectories).Length == 1);

            var forms = s.GetForms(ayse);
            var periodic = forms.Single(f => f.Date == today.AddDays(-100));
            check("formlar kişinin kartıyla", forms.Count == 3 && periodic[Ek2.Name] == "Ayşe Örnekçi" && periodic[Ek2.NationalId] == newId(800) && periodic["sigara_yil"] == "12"
                && periodic["dogum"] == "Merkez / 01.01.1990" && !periodic.Values.ContainsKey("bilinmeyen") && forms.All(f => f.Date <= today));
            check("çalışma koşulları formda ve PDF'te", Ek2Html.Render(periodic, null).Contains("Çalışma koşulları: GECE ÇALIŞABİLİR, YÜKSEKTE ÇALIŞAMAZ")
                && forms.Single(f => f.Date == today.AddDays(-30))[Ek2.Conditions] == "Kanaat: çalışamaz");
            check("aktarılan koşullar seçenek olarak okunur", WorkConditions.Read(periodic[Ek2.Conditions]) is { Other: "" } read && WorkConditions.Join(read.Chosen, "") == periodic[Ek2.Conditions]);
            var mixed = WorkConditions.Read("Kanaat: çalışamaz, yüksekte çalışamaz., YÜKSEKTE ÇALIŞABİLİR, Ağır kaldıramaz");
            check("listede olmayan koşul ve çelişen ikincisi kaybolmaz", mixed.Chosen.Single(x => x.Length > 0) == "YÜKSEKTE ÇALIŞAMAZ" && mixed.Other == "Kanaat: çalışamaz, YÜKSEKTE ÇALIŞABİLİR, Ağır kaldıramaz");
            check("kaldırılan KKD seçeneği eski formda Diğer'de kalır", WorkConditions.Read("GÜRÜLTÜLÜ ALANDA KKD KULLANARAK ÇALIŞABİLİR") is { Other: "GÜRÜLTÜLÜ ALANDA KKD KULLANARAK ÇALIŞABİLİR" } old && old.Chosen.All(x => x.Length == 0));
            check("bütün koşullar tek tek okunur", WorkConditions.Groups.SelectMany(g => g.Options).All(o => WorkConditions.Read(o.Text) is { Other: "" } one && one.Chosen.Single(x => x.Length > 0) == o.Text));
            var unfit = periodic with { Values = new Dictionary<string, string>(periodic.Values) { [Ek2.FitFor] = "KESİM", [Ek2.Conditions] = WorkConditions.Unfit } };
            check("devam edemez: PDF'te elverişli işi yazmaz", Ek2Html.Render(unfit, null) is var page && page.Contains("1- (-) işinde") && page.Contains("Çalışma koşulları: ÇALIŞMAYA DEVAM EDEMEZ") && !page.Contains("KESİM işinde"));
            var exams = s.GetExams(ayse).Where(x => x.Type == ExamType.General).ToList();
            check("formlar muayene geçmişine", exams.Count == 3 && exams.Single(x => x.Date == today.AddDays(-30)) is { Reason: "Yer değişikliği" } moved && moved.Note.Contains("İSG programı")
                && s.GetEmployee(ayse)[ExamType.General].Last == today.AddDays(-30));
            check("vesikalık eklendi, olan korundu", s.GetPhoto(ayse)!.SequenceEqual(PhotoA) && s.GetPhoto(ece)!.SequenceEqual(PhotoB));
            check("adıyla bulunanın kimlik no'su yazıldı", s.GetEmployee(ali).Employee.NationalId == newId(801) && s.GetForms(ali).Single()[Ek2.NationalId] == newId(801));
            check("aynı günün formu yinelenmez", s.GetForms(ece).Count == 1 && s.GetForms(ece)[0]["an_sigara"] == "Evet" && s.GetExams(ece).Count(x => x.Type == ExamType.General) == 1);
            check("işlem kaydında", s.GetAudit().Count(a => a.Action == "İSG programından aktarıldı") == 3);

            var again = s.ImportIsg(people, backup: false);
            check("ikinci kez aktarmak bir şey eklemez", again is { People: 3, Forms: 0, Exams: 0, Photos: 0, NationalIds: 0 } && s.GetForms(ayse).Count == 3);

            // Yanlış eşleşme yüzünden kaldırılanlar yeniden aktarınca geri gelmez.
            s.RemoveForm(s.GetForms(ayse).Single(f => f.Date == today.AddDays(-500)).Id);
            s.RemoveExam(s.GetExams(ayse).Single(x => x.Type == ExamType.General && x.Date == today.AddDays(-500)).Id);
            s.SetPhoto(ayse, null);
            check("kaldırılanlar önizlemede yok", s.PreviewIsg([.. people.Select(p => p.Key)]) is { Forms: 0, Exams: 0, Photos: 0 });
            check("kaldırılan form, muayene ve vesikalık geri gelmez", s.ImportIsg(people, backup: false) is { Forms: 0, Exams: 0, Photos: 0 }
                && s.GetForms(ayse).Count == 2 && s.GetPhoto(ayse) is null && s.GetEmployee(ayse)[ExamType.General].Last == today.AddDays(-30));

            // Numarasız formlar tarihlerinden tanınır; bozuk değerler dosyayı düşürmez.
            object Unnumbered(int ago) => new { tarih = today.AddDays(-ago).ToString("yyyy-MM-dd"), tur = "Periyodik", degerler = new Dictionary<string, string> { ["an_sigara"] = "Hayır" } };
            var plain = IsgFile.Read(WriteFile(folder, Person(7, newId(801), "Ali Adsız", null, Unnumbered(300), Unnumbered(400))));
            check("numarasız iki form ikisi de aktarılır", s.ImportIsg(plain, backup: false) is { Forms: 2 } && s.GetForms(ali).Count == 3
                && s.ImportIsg(plain, backup: false) is { Forms: 0, Exams: 0 });
            var odd = IsgFile.Read(WriteFileRaw(folder,
                """{"kisiler":[null,{"excel_satir":"6","kimlik_no":"1","ad_soyad":"X Y","vesikalik_jpeg":"AQID","formlar":[{"tarih":"2026-01-01","isg_no":"5"},3]}]}"""));
            check("beklenmeyen değerler okunur", odd is [{ Row: 0, Forms: [{ SourceNo: 0 }] } o] && !o.Key.HasPhoto);

            // Yeni formun işyeri, onu yazan en yeni formdan (İSG programı formlarında işyeri yok).
            check("işyeri boş gelmez", s.NewForm(ayse)["isyeri_unvan"] == Ek2.DefaultWorkplace["isyeri_unvan"]);
            s.SaveForm(new MedicalForm(0, ali, today.AddDays(-700), new Dictionary<string, string> { ["isyeri_unvan"] = "Deneme Ltd" }));
            check("işyeri eski formdan gelir", s.NewForm(ayse)["isyeri_unvan"] == "Deneme Ltd");

            refuses("başka JSON", "aktarma dosyası değil", () => IsgFile.Read(WriteFileRaw(folder, "{\"a\":1}")));
            refuses("bozuk dosya", "okunamadı", () => IsgFile.Read(WriteFileRaw(folder, "PK bozuk")));
            refuses("boş liste", "kişi yok", () => IsgFile.Read(WriteFileRaw(folder, "{\"kisiler\":[]}")));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static string WriteFileRaw(string folder, string text)
    {
        var path = Path.Combine(folder, $"ham-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, text);
        return path;
    }
}
