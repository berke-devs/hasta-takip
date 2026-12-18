using System.IO.Compression;
using HastaTakip.Core;
using HastaTakip.Core.Data;
using HastaTakip.Core.Import;

/// <summary>Periyodik muayene tablosunun okunması ve aktarılması; uydurma kişilerle.</summary>
internal static class ImportChecks
{
    private static readonly string[] Header =
    [
        "", "ADI ve SOYADI", "BEYAZ - MAVİ  YAKA ", "ERKEK -  KADIN", "ÇALIŞTIĞI BÖLÜM", "T.C. KİMLİK NO", "İŞE GİRİŞ TARİHİ", "AÇIKLAMA", "SON MUAYENE TARİHİ",
        "PLANLANAN  \nTARİH", "SON AKCİĞER GRAFİSİ", "PLANLANAN TARİH", "SON GÖRME MUAYENESİ", "PLANLANAN TARİH", "SON İŞİTME TESTİ", "PLANLANAN TARİH",
        "YÜKSEKTE ÇALIŞMA MUAYENESİ", "DURUM BİLDİRİR RAPOR", "PERİYODİK MUAYENE KAPSAMINDA TETKİKLER",
    ];

    /// <summary>Sayı verilen hücre Excel'deki gibi sayı, metin verilen metin yazılır.</summary>
    public static void WriteSheet(string path, params object?[][] rows)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Part(string name, string text)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        static string Cell(object? value, int column, int row) => value switch
        {
            null or "" => "",
            int n => $"<c r=\"{(char)('A' + column)}{row}\"><v>{n}</v></c>",
            _ => $"<c r=\"{(char)('A' + column)}{row}\" t=\"inlineStr\"><is><t>{System.Security.SecurityElement.Escape((string)value)}</t></is></c>",
        };
        string Row(object?[] cells, int row) => $"<row r=\"{row}\">{string.Concat(cells.Select((c, i) => Cell(c, i, row)))}</row>";
        Part("xl/workbook.xml", $"<workbook xmlns=\"{main}\" xmlns:r=\"{rel}\"><sheets><sheet name=\"2024\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
        Part("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
        Part("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{main}\"><sheetData>{Row(Header, 5)}{string.Concat(rows.Select((r, i) => Row(r, i + 6)))}</sheetData></worksheet>");
    }

    /// <summary>Deneme tablosu: A'dan başlayarak gerçek tablonun sütunları.</summary>
    public static object?[][] Sample(DateOnly today, Func<int, string> newId)
    {
        int Day(int ago) => (int)today.AddDays(-ago).ToDateTime(TimeOnly.MinValue).ToOADate();
        object?[] Line(string name, string collar, string gender, string department, string id, int general, int period, int hearing, object? height = null, object? tests = null) =>
            [1, name, collar, gender, department, id, Day(900), null, Day(general), Day(general - period), Day(100), Day(100 - 1050),
                Day(20), Day(20 - (collar == "M" ? 345 : 1000)), Day(20), Day(20 - hearing), height, null, tests];
        var twin = newId(905);
        return
        [
            Line("İĞDE IŞIK ÖRNEK", "M", "E", "BOYAHANE", newId(900), 100, 700, 45, "TEKRAR ODYO"), // 6
            Line("AYŞE ÖRNEK", "M", "K", "BOYAHANE", newId(901), 100, 165, 345), // 7
            Line("FATMA ÖRNEK", "B", "K", "MUHASEBE ", newId(902), 100, 345, 1000), // 8
            Line("ALİ ÖRNEK (engelli)", "M", "E", "AYIKLAMA", "", 100, 165, 345, "xxx", "XXX"), // 9
            Line("VELİ ÖRNEK", "M", "M", "KALİTE KONTROL", "12345678901", 10, 120, 345), // 10
            [1, "EKSİK KİŞİ", null, null, null, null, null, null, null, null, null, null, null, null, Day(5)], // 11
            [1, "YAZI TARİH", "B", "E", "İ G UZMANI", newId(903), "11.09.2018", null, today.AddDays(-50).ToString("dd.MM.yyyy"), -27035429, "İSTENDİ", null, Day(20), null, Day(26000), null], // 12
            Line("CAN ÖRNEK", "M", "E", "PAKETLEME", twin, 300, 700, 345), // 13
            Line("CAN DENİZ ÖRNEK", "M", "E", "PAKETLEME", twin, 200, 700, 345), // 14
            Line("BAŞKA BİRİ", "M", "E", "KESİM", newId(906), 300, 700, 345), // 15
            Line("DAHA BAŞKASI", "M", "E", "KESİM", newId(906), 200, 700, 345), // 16
        ];
    }

    public static void Run(Action<string, bool> check, Action<string, string, Action> refuses, Func<int, string> newId)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "HastaTakip-Aktar-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            using var s = HealthService.Open(Path.Combine(folder, "veri"));
            s.CreateFirstUser("deneme", "Deneme", "deneme-sifresi");
            var file = Path.Combine(folder, "tablo.xlsx");
            WriteSheet(file, Sample(s.Today, newId));
            var plan = EmployeeSheet.Read(file, s.Rules, s.Today);
            ImportPerson At(int row) => plan.People.Single(p => p.Row == row);
            bool Told(int row, string text) => plan.Remarks.Any(r => r.Row == row && r.Text.Contains(text));

            check("ad ayrılır, Türkçe büyük harf", At(6).Employee is { FirstName: "İğde Işık", LastName: "Örnek", DepartmentName: "Boyahane", Note: "TEKRAR ODYO", WorksAtHeight: false });
            check("engelli addan okunur", At(9).Employee is { FullName: "Ali Örnek", Disabled: true, WorksAtHeight: true, NationalId: "" } e9 && e9.Note == "Periyodik muayene kapsamında tetkikler: var" && Told(9, "TC no boş"));
            check("120 gün yeni giren", At(10).Employee is { NewHire: true, Gender: Gender.Male, NationalId: "", Note: "Tablodaki hatalı TC no: 12345678901" } && Told(10, "\"M\""));
            check("eksik satır aktarılmaz, söylenir", plan.People.All(p => p.Row != 11) && plan.Remarks[0] is { Row: 11, Left: true, Text: var t11 } && t11.Contains("yaka, cinsiyet, bölüm"));
            check("yazı tarih ve bozuk hücreler", At(12) is { Employee: { HireDate: { Year: 2018 }, DepartmentName: "İş Güvenliği Uzmanı" } e12, Exams: { Count: 2 } x12 }
                && x12[0] is { Type: ExamType.General, Next: null } && Told(12, "İşitme"));
            check("İSTENDİ yazan grafi okunur", At(12).Requested is [ExamType.ChestXray] && !At(12).Employee.Note.Contains("İSTENDİ") && Told(12, "sonucu bekleniyor") && At(13).Requested is []);
            check("aynı TC, aynı kişi birleşir", plan.People.All(p => p.Row != 14) && At(13).Employee.FullName == "Can Deniz Örnek" && At(13).Exams.Count(x => x.Type == ExamType.General) == 2);
            check("aynı TC, başka kişi: ikisinde de boş", At(15).Employee.NationalId == "" && At(16).Employee.NationalId == "" && Told(15, "15 ve 16"));

            int D(int ago) => (int)s.Today.AddDays(-ago).ToDateTime(TimeOnly.MinValue).ToOADate();
            var heightFile = Path.Combine(folder, "yuksek.xlsx");
            WriteSheet(heightFile, new object?[] { 1, "YÜKSEK ÖRNEK", "M", "E", "KESİM", newId(907), D(900), null, D(100), null, null, null, null, null, null, null, D(30), D(40), "5" });
            var high = EmployeeSheet.Read(heightFile, s.Rules, s.Today).People.Single().Employee;
            check("yüksekte çalışma ve rapor sütunundaki tarih okunur", high.WorksAtHeight
                && high.Note.Contains($"Yüksekte çalışma muayenesi (tabloda): {s.Today.AddDays(-30):dd.MM.yyyy}")
                && high.Note.Contains($"Durum bildirir rapor: {s.Today.AddDays(-40):dd.MM.yyyy}") && high.Note.Contains("tetkikler: 5"));

            var result = s.ImportEmployees(plan.People);
            check("aktarıldı", result is { People: 9, Skipped.Count: 0 } && s.GetEmployees().Count == 9 && result.Departments == 2);
            EmployeeStatus Of(string name) => s.GetEmployees().Single(x => x.Employee.FullName == name);
            check("tablodaki sonraki tarih durur", Of("İğde Işık Örnek") is var igde && igde[ExamType.General].DaysLeft == 600 && igde[ExamType.Hearing].DaysLeft == 25 && igde[ExamType.Hearing].State == ExamState.Soon);
            check("istendi aktarılır", Of("Yazı Tarih")[ExamType.ChestXray] is { State: ExamState.Requested, RequestedOn: null, Last: null, RequestedBy: "Deneme" }
                && s.GetEmployees().Count(x => x[ExamType.ChestXray].State == ExamState.Requested) == 1);
            check("vardiyalı ve vardiyasız kadın", Of("Ayşe Örnek")[ExamType.General].DaysLeft == 65 && Of("Fatma Örnek")[ExamType.General].DaysLeft == 245);
            check("süreyle aynı olan saklanmaz", s.GetExams(Of("Ayşe Örnek").Employee.Id).All(x => x.Next is null) && s.GetExams(igde.Employee.Id).Count(x => x.Next is not null) == 2);
            check("ikinci aktarma kimseyi yinelemez", s.ImportEmployees(plan.People) is { People: 0, Exams: 0, Skipped.Count: 9 } && s.GetEmployees().Count == 9);
            check("aktarmadan önce yedek", Directory.GetFiles(s.DailyBackupFolder, "aktarma-oncesi-*").Length >= 1);

            // Kimlik no'suz kişinin öbür bilgileri değişebilir; yurt dışından gelende pasaport no da olur (büyük harfe çevrilir)
            var ali = Of("Ali Örnek").Employee;
            s.SaveEmployee(ali with { Note = "" });
            s.SaveEmployee(ali with { NationalId = "u1234567" });
            check("pasaport no kimlik no olur", Of("Ali Örnek").Employee.NationalId == "U1234567");
            ali = Of("Ali Örnek").Employee;
            s.SaveEmployee(ali with { NationalId = newId(910) });
            check("sonradan TC yazılır", Of("Ali Örnek").Employee.NationalId == newId(910));

            // Durumu değişen kişide eski tarih kalmaz; yeni kontrol de süreye döner
            s.SaveEmployee(igde.Employee with { Disabled = true });
            check("engelli işaretlenince süre işler", Of("İğde Işık Örnek") is var changed && changed[ExamType.General].DaysLeft == 65 && changed[ExamType.Hearing].DaysLeft == 25);
            s.AddExams([igde.Employee.Id], [ExamType.Hearing], s.Today, "");
            check("yeni kontrolde süre geçerli", Of("İğde Işık Örnek")[ExamType.Hearing].DaysLeft == 345);
            s.AddExams([igde.Employee.Id], [ExamType.Vision], s.Today, "", s.Today.AddDays(60));
            check("hekimin tarihi", Of("İğde Işık Örnek")[ExamType.Vision].DaysLeft == 60 && s.GetExams(igde.Employee.Id)[0].Next == s.Today.AddDays(60));
            refuses("sonraki tarih geride olamaz", "sonra olmalı", () => s.AddExams([ali.Id], [ExamType.Vision], s.Today, "", s.Today));

            File.WriteAllText(Path.Combine(folder, "bozuk.xlsx"), "excel değil");
            refuses("bozuk dosya", "okunamadı", () => EmployeeSheet.Read(Path.Combine(folder, "bozuk.xlsx"), s.Rules, s.Today));
            refuses("başka tablo", "bulunamadı", () => EmployeeSheet.Parse([new XlsxSheet("A", [(1, new Dictionary<string, string> { ["A"] = "Ürün" })])], s.Rules, s.Today));
            s.SaveUser(new AppUser(0, "saglik", "Sağlık", Role.Health, true), "deneme-saglik");
            s.Logout();
            s.Login("saglik", "deneme-saglik");
            refuses("yalnız yönetici aktarır", "yalnız yönetici", () => s.ImportEmployees(plan.People));

            // Önceki sürümün dosyası açılınca yükselir, kayıtları durur
            var old = Directory.CreateDirectory(Path.Combine(folder, "eski")).FullName;
            using (var fresh = HealthService.Open(old))
            {
                fresh.CreateFirstUser("deneme", "Deneme", "deneme-sifresi");
                fresh.SaveEmployee(new Employee { FirstName = "Eski", LastName = "Kayıt", NationalId = newId(920), Gender = Gender.Male, Collar = Collar.Blue, DepartmentId = 1 },
                    new Dictionary<ExamType, DateOnly> { [ExamType.General] = fresh.Today });
            }
            using (var db = new SqliteDatabase(Path.Combine(old, HealthService.FileName)))
            {
                db.Execute("ALTER TABLE exam DROP COLUMN next_date");
                db.Execute("DROP INDEX ux_employee_national_id");
                db.Execute("CREATE UNIQUE INDEX ux_employee_national_id ON employee (national_id)");
                db.Execute("PRAGMA user_version = 2");
                db.Execute("DROP TABLE exam_request"); // 3.0.3 ve öncesinde yok
            }
            using (var upgraded = HealthService.Open(old))
            {
                upgraded.Login("deneme", "deneme-sifresi");
                check("eski dosyada istek", upgraded.RequestExams([upgraded.GetEmployees().Single().Employee.Id], ExamType.ChestXray, null) == 1);
                check("eski dosya yükseldi", upgraded.GetEmployees().Single()[ExamType.General].DaysLeft == 730 && upgraded.ImportEmployees(plan.People).People == 9);
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
