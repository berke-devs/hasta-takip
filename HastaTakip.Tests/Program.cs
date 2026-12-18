using HastaTakip.Core;
using HastaTakip.Core.Data;

// Kuralların ve veri katmanının denetimleri: dotnet run --project HastaTakip.Tests
// Geçici bir klasörde çalışır, gerçek veriye dokunmaz. Aşağıdaki şifreler yalnız bu geçici klasörün uydurma kullanıcılarınındır.
var failures = 0;
var count = 0;
var folder = Path.Combine(Path.GetTempPath(), "HastaTakip-Deneme-" + Guid.NewGuid().ToString("N"));
var now = new DateTime(2026, 12, 14, 9, 0, 0);

void Check(string name, bool ok)
{
    count++;
    if (ok) return;
    failures++;
    Console.WriteLine("HATA: " + name);
}
void Refuses(string name, string expected, Action action)
{
    try { action(); Check(name + " (hata beklenirdi)", false); }
    catch (UserException e) { Check($"{name}: {e.Message}", e.Message.Contains(expected)); }
}
static string NewId(int seed)
{
    var d = new int[11];
    var text = (100000000 + seed * 7919).ToString();
    for (var i = 0; i < 9; i++) d[i] = text[i] - '0';
    d[9] = (((d[0] + d[2] + d[4] + d[6] + d[8]) * 7 - (d[1] + d[3] + d[5] + d[7])) % 10 + 10) % 10;
    d[10] = d.Take(10).Sum() % 10;
    return string.Concat(d);
}

try
{
    var rules = new ExamRules();
    var today = DateOnly.FromDateTime(now);
    var man = new Employee { Gender = Gender.Male, Collar = Collar.Blue };
    var woman = new Employee { Gender = Gender.Female, Collar = Collar.White };

    // Eski programın günleri ve önceliği
    Check("erkek 730", rules.PeriodDays(man, ExamType.General) == 730);
    Check("kadın 345", rules.PeriodDays(woman, ExamType.General) == 345);
    Check("vardiyalı kadın 165", rules.PeriodDays(woman with { Collar = Collar.Blue }, ExamType.General) == 165);
    Check("yeni giren 120", rules.PeriodDays(man with { NewHire = true }, ExamType.General) == 120);
    Check("engelli 165", rules.PeriodDays(woman with { Disabled = true }, ExamType.General) == 165);
    Check("engelli ve yeni: 165", rules.PeriodDays(man with { Disabled = true, NewHire = true }, ExamType.General) == 165);
    Check("akciğer 1050", rules.PeriodDays(man, ExamType.ChestXray) == 1050);
    Check("görme mavi 345, beyaz 1000", rules.PeriodDays(man, ExamType.Vision) == 345 && rules.PeriodDays(woman, ExamType.Vision) == 1000);
    Check("işitme mavi 345, beyaz 1000", rules.PeriodDays(man, ExamType.Hearing) == 345 && rules.PeriodDays(woman, ExamType.Hearing) == 1000);

    // Sınır günleri
    ExamStatus At(int daysAgo) => rules.Evaluate(woman, ExamType.General, today.AddDays(-daysAgo), today);
    Check("dün doldu: gecikti", At(346) is { State: ExamState.Overdue, DaysLeft: -1 });
    Check("bugün doluyor: yaklaşıyor", At(345) is { State: ExamState.Soon, DaysLeft: 0 });
    Check("30 gün kala: yaklaşıyor", At(315) is { State: ExamState.Soon, DaysLeft: 30 });
    Check("31 gün kala: tamam", At(314) is { State: ExamState.Ok, DaysLeft: 31 });
    Check("hiç yapılmamış", rules.Evaluate(woman, ExamType.General, null, today).State == ExamState.Missing);
    var height = man with { WorksAtHeight = true };
    Check("yüksekte çalışmayan", rules.Evaluate(man, ExamType.WorkAtHeight, null, today).State == ExamState.NotRequired);
    Check("yüksekte: yapılmamış", rules.Evaluate(height, ExamType.WorkAtHeight, null, today).State == ExamState.Missing);
    Check("yüksekte: tekrarı yok", rules.Evaluate(height, ExamType.WorkAtHeight, today.AddDays(-3000), today) is { State: ExamState.Ok, Next: null });

    Check("arama: ışık", TurkishText.Matches("isik MON", "Işık Örnek", "Montaj") && !TurkishText.Matches("isik depo", "Işık Örnek", "Montaj"));
    Check("arama: özel işaretler", !TurkishText.Matches("'[*%", "Işık Örnek"));
    Check("TC denetimi", NationalId.IsValid(NewId(1)) && !NationalId.IsValid("12345678901") && !NationalId.IsValid("00000000000") && !NationalId.IsValid("1234"));

    long montaj, muhasebe, ali, veli, ece;
    using (var s = HealthService.Open(folder, () => now))
    {
        Refuses("girişsiz okuma", "giriş", () => s.GetEmployees());
        Check("ilk kullanıcı gerekiyor", s.NeedsFirstUser);
        Refuses("kısa şifre", "en az 8", () => s.CreateFirstUser("deneme", "Deneme Yönetici", "kisa"));
        s.CreateFirstUser("Deneme", "Deneme Yönetici", "deneme-yonetici");
        Refuses("ikinci ilk kullanıcı", "zaten", () => s.CreateFirstUser("baska", "Başka", "deneme-yonetici"));

        montaj = s.GetDepartments().First(d => d.Name == "Montaj").Id;
        muhasebe = s.GetDepartments().First(d => d.Name == "Muhasebe").Id;
        var input = new Employee
        {
            FirstName = " Ali ", LastName = "Örnek", NationalId = NewId(1), Gender = Gender.Male, Collar = Collar.Blue, DepartmentId = montaj,
            NewHire = true, HireDate = today,
        };
        ali = s.SaveEmployee(input, new Dictionary<ExamType, DateOnly> { [ExamType.General] = new(2026, 12, 1), [ExamType.Hearing] = new(2026, 6, 1) });
        Check("ad kırpıldı", s.GetEmployee(ali).Employee.FirstName == "Ali");
        Check("yeni giren: 31.03.2027", s.GetEmployee(ali)[ExamType.General].Next == new DateOnly(2027, 3, 31));
        Check("girilmeyen kontrol yapılmadı", s.GetEmployee(ali)[ExamType.Vision].State == ExamState.Missing);

        // Eski "Güncelle" hatası: kaydetmek hiçbir tarihi kaydırmamalı, işitme kendi tarihinden hesaplanmalı.
        s.SaveEmployee(s.GetEmployee(ali).Employee with { Note = "not" });
        Check("kaydedince 120 gün korunur", s.GetEmployee(ali)[ExamType.General].Next == new DateOnly(2027, 3, 31));
        Check("işitme kendi tarihinden", s.GetEmployee(ali)[ExamType.Hearing].Next == new DateOnly(2027, 5, 12));

        Refuses("aynı TC", "Ali Örnek", () => s.SaveEmployee(input with { FirstName = "Veli" }));
        Refuses("çok uzun kimlik no", "20 karakter", () => s.SaveEmployee(input with { NationalId = new string('1', 21) }));
        Refuses("boş ad", "Adı", () => s.SaveEmployee(input with { FirstName = " ", NationalId = NewId(9) }));
        Refuses("cinsiyet seçilmemiş", "Cinsiyet", () => s.SaveEmployee(input with { Gender = 0, NationalId = NewId(9) }));
        Refuses("yaka ve bölüm uyuşmuyor", "beyaz yaka", () => s.SaveEmployee(input with { DepartmentId = muhasebe, NationalId = NewId(9) }));
        Refuses("ileri tarih", "ileri olamaz", () => s.AddExams([ali], [ExamType.Vision], today.AddDays(1), ""));
        // Kontrolün nedeni: periyodik boş saklanır, listede olmayan reddedilir, işlem kaydına yazılır
        s.AddExams([ali], [ExamType.Vision], today.AddDays(-3), "", null, "Yer değişikliği");
        s.AddExams([ali], [ExamType.Vision], today.AddDays(-4), "", null, Labels.Periodic);
        Check("yer değişikliği nedeni", s.GetExams(ali).Single(x => x.Date == today.AddDays(-3)).Reason == "Yer değişikliği" && s.GetExams(ali).Single(x => x.Date == today.AddDays(-4)).Reason == "");
        Check("neden işlem kaydında", s.GetAudit().Any(x => x.Detail.Contains("(yer değişikliği)")));
        Refuses("bilinmeyen neden", "listeden", () => s.AddExams([ali], [ExamType.Vision], today.AddDays(-5), "", null, "Uydurma"));
        foreach (var x in s.GetExams(ali).Where(x => x.Date == today.AddDays(-3) || x.Date == today.AddDays(-4))) s.RemoveExam(x.Id);

        veli = s.SaveEmployee(
            new Employee { FirstName = "Veli", LastName = "Örnek", NationalId = NewId(2), Gender = Gender.Male, Collar = Collar.Blue, DepartmentId = montaj, Disabled = true },
            new Dictionary<ExamType, DateOnly> { [ExamType.General] = today.AddDays(-200) });
        ece = s.SaveEmployee(new Employee
        {
            FirstName = "Ece", LastName = "Örnek", NationalId = NewId(3), Gender = Gender.Female, Collar = Collar.White, DepartmentId = muhasebe, Note = "gizli not",
        });
        Check("engelli gecikti listesinde", s.GetEmployees().Single(x => x[ExamType.General].State == ExamState.Overdue).Employee.Id == veli);

        // TC no düzeltmesi gerçekten kaydedilir
        s.SaveEmployee(s.GetEmployee(ali).Employee with { NationalId = NewId(4) });
        Check("TC düzeltildi", s.GetEmployee(ali).Employee.NationalId == NewId(4) && s.GetEmployees().Count == 3);

        Check("toplu ekleme 6 kayıt", s.AddExams([ali, veli, ece], [ExamType.Vision, ExamType.ChestXray], today, "araç geldi") == 6);
        Check("aynı gün yinelenmez", s.AddExams([ali, veli, ece], [ExamType.Vision], today, "") == 0);
        s.AddExams([ali], [ExamType.Vision], today.AddDays(-400), "");
        Check("eski kayıt son tarihi değiştirmez", s.GetEmployee(ali)[ExamType.Vision].Last == today && s.GetExams(ali).Count(x => x.Type == ExamType.Vision) == 2);
        s.RemoveExam(s.GetExams(ali).First(x => x.Type == ExamType.Vision).Id);
        Check("kaldırınca önceki tarih", s.GetEmployee(ali)[ExamType.Vision] is { State: ExamState.Overdue } v && v.Last == today.AddDays(-400));

        // Dışarıda yapılan grafi: istenir, sonucu gelince istek kapanır
        ExamStatus Chest(long id) => s.GetEmployee(id)[ExamType.ChestXray];
        Refuses("yalnız grafi istenir", "Yalnız akciğer", () => s.RequestExams([ali], ExamType.Vision, today));
        Refuses("yapılmış günün isteği", "tarihinde yapılmış", () => s.RequestExams([ali], ExamType.ChestXray, today));
        Refuses("ileri tarihli istek", "ileri olamaz", () => s.RequestExams([ali], ExamType.ChestXray, today.AddDays(1)));
        foreach (var x in s.GetExams(ali).Concat(s.GetExams(veli)).Where(x => x.Type == ExamType.ChestXray)) s.RemoveExam(x.Id);
        Check("istendi", s.RequestExams([ali, veli], ExamType.ChestXray, today.AddDays(-5)) == 2
            && Chest(ali) is { State: ExamState.Requested, Last: null } w && w.RequestedOn == today.AddDays(-5) && w.RequestedBy.Length > 0);
        Check("aynı istek yinelenmez, tarihi düzelir", s.RequestExams([ali], ExamType.ChestXray, today.AddDays(-5)) == 0 && s.RequestExams([ali], ExamType.ChestXray, today.AddDays(-4)) == 1);
        s.AddExams([ali], [ExamType.ChestXray], today.AddDays(-1100), "");
        Check("eski grafi isteği kapatmaz", Chest(ali) is { State: ExamState.Requested, DaysLeft: -50 } && s.CollectReminders().Open.All(x => x.Type != ExamType.ChestXray));
        s.AddExams([ali], [ExamType.ChestXray], today.AddDays(-1), "");
        Check("sonuç gelince istek kapanır", Chest(ali) is { State: ExamState.Ok, RequestedOn: null });
        s.CancelRequest(veli, ExamType.ChestXray);
        Check("istek kaldırılır", Chest(veli).State == ExamState.Missing);

        s.SetEmployeeActive(veli, false);
        Check("ayrılan listede yok", s.GetEmployees().Count == 2 && s.GetEmployees(includeLeft: true).Count == 3);
        s.SetEmployeeActive(veli, true);

        Refuses("sıfır gün", "1 ile 3650", () => s.SaveRules(s.Rules with { GeneralMale = 0 }));
        s.SaveRules(s.Rules with { HearingBlue = 100 });
        Check("süre değişince tarih değişir", s.GetEmployee(ali)[ExamType.Hearing].Next == new DateOnly(2026, 9, 9));
        var aliCard = s.GetEmployee(ali).Employee;
        s.SaveEmployee(aliCard with { GeneralDays = 10 }, opened: aliCard);
        var aliNow = s.GetEmployee(ali);
        Check("kişiye özel aralık", aliNow.Employee.GeneralDays == 10 && aliNow[ExamType.General].Last is { } aliLast && aliNow[ExamType.General].Next == aliLast.AddDays(10));
        Refuses("sıfır günlük aralık", "1 ile 3650", () => s.SaveEmployee(aliNow.Employee with { GeneralDays = 0 }, opened: aliNow.Employee));
        Check("aralık kayıtta, içeriksiz", s.GetAudit().Any(a => a.Detail.Contains("Muayene kontrol aralığı değişti")));
        s.SaveEmployee(aliNow.Employee with { GeneralDays = null }, opened: aliNow.Employee);
        Check("kurala dönüş", s.GetEmployee(ali).Employee.GeneralDays is null);

        Refuses("dolu bölüm kapatılmaz", "çalışan var", () => s.SaveDepartment(s.GetDepartments().First(d => d.Id == montaj) with { Active = false }));
        Refuses("aynı adlı bölüm", "aynı adlı", () => s.SaveDepartment(new Department(0, "MONTAJ", Collar.Blue, false, true)));
        s.SaveDepartment(new Department(0, "Laboratuvar", Collar.White, true, true));
        Check("bölüm eklendi", s.GetDepartments().Any(d => d is { Name: "Laboratuvar", VisionCare: true }));

        s.SaveUser(new AppUser(0, "izleyen", "İzleyen Kişi", Role.Viewer, true), "deneme-izleyici");
        s.SaveUser(new AppUser(0, "hemsire", "Sağlık Kişi", Role.Health, true), "deneme-saglik");
        Refuses("son yönetici", "En az bir", () => s.SaveUser(s.CurrentUser! with { Role = Role.Viewer }, ""));
        Refuses("aynı kullanıcı adı", "alınmış", () => s.SaveUser(new AppUser(0, "İzleyen", "Başka", Role.Viewer, true), "deneme-izleyici"));
        var copy = s.Backup(folder);
        using (var db = new SqliteDatabase(copy)) Check("yedekte 3 çalışan", db.Number("SELECT COUNT(*) FROM employee") == 3);
        s.DailyBackup();
        s.DailyBackup();
        Check("günlük yedek tek", Directory.GetFiles(s.DailyBackupFolder).Length == 1);
    }

    using (var s = HealthService.Open(folder, () => now))
    {
        Check("süre kalıcı", s.Rules.HearingBlue == 100);
        s.Login("İZLEYEN", "deneme-izleyici");
        var seen = s.GetEmployee(ece).Employee;
        Check("izleyici TC ve notu görmez", seen is { NationalId: "", Note: "" } && s.GetExams(ali).All(x => x.Note == ""));
        Check("izleyicide engelli tarihi doğru", s.GetEmployee(veli)[ExamType.General].State == ExamState.Overdue && !s.GetEmployee(veli).Employee.Disabled);
        Refuses("izleyici yazamaz", "yetkiniz yok", () => s.AddExams([ali], [ExamType.General], today, ""));
        Refuses("izleyici kayıtları görmez", "yalnız yönetici", () => s.GetAudit());
        Refuses("izleyici muayene formunu görmez", "yetkiniz yok", () => s.GetForms(ali));
        Refuses("izleyici vesikalığı görmez", "yetkiniz yok", () => s.GetPhoto(ali));
        s.Logout();

        s.Login("hemsire", "deneme-saglik");
        Check("sağlık personeli yazar", s.AddExams([ece], [ExamType.General], today, "") == 1);
        Refuses("sağlık personeli süre değiştiremez", "yalnız yönetici", () => s.SaveRules(new ExamRules()));
        Refuses("yanlış eski şifre", "Şu anki", () => s.ChangeMyPassword("yanlis", "yeni-deneme-sifre"));
        s.ChangeMyPassword("deneme-saglik", "yeni-deneme-sifre");
        s.Logout();

        for (var i = 0; i < 5; i++) Refuses("yanlış şifre", "yanlış", () => s.Login("hemsire", "deneme-saglik"));
        Refuses("kilitlendi", "yanlış deneme", () => s.Login("hemsire", "yeni-deneme-sifre"));
        now = now.AddMinutes(6);
        s.Login("hemsire", "yeni-deneme-sifre");
        s.Logout();

        s.Login("deneme", "deneme-yonetici");
        var audit = s.GetAudit();
        Check("kayıtta TC açık yazılmaz", !audit.Any(a => a.Detail.Contains(NewId(1)) || a.Detail.Contains(NewId(4))));
        Check("kayıtta ne değişti", audit.Any(a => a.Action == "Süreler değiştirildi" && a.Detail.Contains("345 → 100")));
        Check("kayıtta kim yaptı", audit.Any(a => a.User == "Sağlık Kişi" && a.Action == "Kontrol eklendi" && a.Subject == "Ece Örnek"));

        // Muayene formu (EK-2)
        var blank = s.NewForm(ali);
        var xray = s.GetEmployee(ali)[ExamType.ChestXray].Last;
        Check("yeni formda kart, işyeri, grafi", blank is { Id: 0 } && blank[Ek2.Name] == "Ali Örnek" && blank["isyeri_unvan"].StartsWith("ÖRNEK") && blank[Ek2.FitFor] == "MONTAJ"
            && blank[Ek2.Xray] == (xray?.ToString("dd.MM.yyyy") ?? ""));
        var values = new Dictionary<string, string>(blank.Values)
        {
            ["dogum"] = "Merkez 1990", [Ek2.Smoking] = Ek2.Yes, ["sigara_adet"] = "10", ["bilinmeyen"] = "x", [Ek2.Name] = "Sahte Ad", [Ek2.Doctor] = "Dr. Deneme",
            ["fm_deri"] = "<b>kalın</b>",
        };
        var formId = s.SaveForm(blank with { Date = today.AddDays(-3), Values = values });
        var form = s.GetForms(ali).Single();
        Check("form kaydedildi", form is { Version: 1 } && form.Id == formId && form["dogum"] == "Merkez 1990" && !form.Values.ContainsKey("bilinmeyen") && form[Ek2.Name] == "Ali Örnek");
        Refuses("ileri tarihli form", "ileri", () => s.SaveForm(form with { Date = today.AddDays(1) }));
        s.SaveForm(form with { Values = new Dictionary<string, string>(form.Values) { ["kan_grubu"] = "0 Rh+" } });
        Refuses("eski hâli yenisini ezmez", "başka biri", () => s.SaveForm(form));
        var next = s.NewForm(ali);
        Check("yeni form öncekinden gelir", next["dogum"] == "Merkez 1990" && next["kan_grubu"] == "0 Rh+" && next[Ek2.Smoking] == "" && next[Ek2.Doctor] == "Dr. Deneme");
        Check("başkasının yeni formu", s.NewForm(ece) is var other && other["dogum"] == "" && other[Ek2.Doctor] == "Dr. Deneme");
        Check("henüz kaydedilmemiş çalışanın formu", s.NewForm(0) is { EmployeeId: 0 } fresh && fresh[Ek2.Name] == "" && fresh[Ek2.Doctor] == "Dr. Deneme" && fresh["isyeri_unvan"].Length > 0);
        Check("bütün formlar", s.GetAllForms().Count == 1 && s.GetAllForms()[0].EmployeeId == ali);
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];
        s.SetPhoto(ali, jpeg);
        Check("vesikalık", s.GetPhoto(ali) is { } photo && photo.SequenceEqual(jpeg) && s.GetPhoto(veli) is null);
        Refuses("fotoğraf olmayan dosya", "JPEG ya da PNG", () => s.SetPhoto(ali, [1, 2, 3]));
        Check("PDF'te vesikalık", Ek2Html.Render(s.GetForms(ali)[0], jpeg).Contains("data:image/jpeg;base64,/9j/"));
        var summary = Ek2Html.RenderSummary(s.GetForms(ali)[0], jpeg);
        Check("özet PDF", summary.Contains("İŞE GİRİŞ / PERİYODİK") && summary.Contains("ÇALIŞANIN") && summary.Contains("çalışmaya elverişlidir") && summary.Contains("İş Yeri Hekimi")
            && summary.Contains("data:image/jpeg;base64,/9j/") && !summary.Contains("TIBBİ ANAMNEZ") && !summary.Contains("LABORATUVAR"));
        s.SetPhoto(ali, null);
        Check("vesikalık kaldırıldı, kayıtta", s.GetPhoto(ali) is null && s.GetAudit().Any(a => a.Action == "Fotoğraf kaldırıldı"));
        var notices = s.GetNotices();
        Check("bildirimler", notices.Any(n => n.Kind == NoticeKind.Overdue) && notices.All(n => !n.IsRead));
        s.MarkNotices([notices[0].Key], true);
        Check("bildirim okundu", s.GetNotices().First(n => n.Key == notices[0].Key).IsRead && s.GetNotices().Count(n => !n.IsRead) == notices.Count - 1);
        s.DismissNotices([notices[0].Key]);
        Check("kaldırılan bildirim gelmez", s.GetNotices().All(n => n.Key != notices[0].Key));
        Refuses("bozuk bildirim", "bulunamadı", () => s.MarkNotices([""], true));
        var page = Ek2Html.Render(s.GetForms(ali)[0]);
        Check("PDF sayfası", page.Contains("ALİ ÖRNEK") && page.Contains("&lt;b&gt;kalın") && page.Contains("<b>10</b> adet/gün") && page.Contains("DR. DENEME"));
        Check("kayıtta form içeriği yok", s.GetAudit().Any(a => a is { Action: "Muayene formu eklendi", Subject: "Ali Örnek" }) && !s.GetAudit().Any(a => a.Detail.Contains("Merkez")));
        s.RemoveForm(formId);
        Check("form kaldırıldı", s.GetForms(ali).Count == 0);
        Check("beden kitle indeksi", Ek2.BodyMassIndex("177", "94") == "30" && Ek2.BodyMassIndex("1,77", "94") == "30" && Ek2.BodyMassIndex("", "94") == "");
    }

    using (var db = new SqliteDatabase(Path.Combine(folder, "hastatakip.db")))
    {
        Check("şifre düz metin değil", db.Query("SELECT password_hash FROM app_user", r => r.Text(0)).All(h => h.StartsWith("210000.") && !h.Contains("deneme")));
        try
        {
            db.InTransaction(() =>
            {
                db.Execute("DELETE FROM audit");
                throw new InvalidOperationException();
            });
        }
        catch (InvalidOperationException) { }
        Check("yarım kalan iş geri alınır", db.Number("SELECT COUNT(*) FROM audit") > 0);
    }

    // ---- Hatırlatma ----
    // Önceki sürümün veri dosyası: hatırlatma tabloları yok, çalışanlar var.
    using (var db = new SqliteDatabase(Path.Combine(folder, "hastatakip.db")))
    {
        db.Execute("DROP TABLE setting");
        db.Execute("DROP TABLE notice");
        db.Execute("ALTER TABLE exam DROP COLUMN next_date");
        db.Execute("PRAGMA user_version = 1");
    }
    using (var server = new FakeMailServer())
    using (var s = HealthService.Open(folder, () => now))
    {
        now = new DateTime(2026, 12, 11, 8, 30, 0); // cuma
        s.Login("deneme", "deneme-yonetici");
        Check("eski dosya yükseltildi, kayıtlar duruyor", s.GetEmployees().Count == 3 && s.Reminders is { Enabled: false, MailEnabled: false, Port: 587, UseTls: true });
        Check("kapalıyken mail çıkmaz", !s.IsReminderDue && !(await s.RunRemindersAsync()).MailSent && server.Mails.Count == 0);
        now = now.AddDays(3); // pazartesi

        var mail = new ReminderSettings
        {
            Enabled = true, MailEnabled = true, Time = new TimeOnly(8, 30), OwnerName = "Deneme <Sorumlu>", OwnerMail = "sorumlu@deneme.test", Host = "localhost",
            Port = server.Port, UseTls = false, From = "hastatakip@deneme.test",
        };
        Refuses("alıcı adresi yanlış", "denetleyin: sorumlu", () => s.SaveReminders(mail with { OwnerMail = "a@deneme.test, sorumlu" }, ""));
        Refuses("alıcı yok", "adresleri yazın", () => s.SaveReminders(mail with { OwnerMail = " , " }, ""));
        Refuses("çok alıcı", "En çok", () => s.SaveReminders(mail with { OwnerMail = string.Join(",", Enumerable.Range(1, 21).Select(i => $"k{i}@deneme.test")) }, ""));
        Refuses("sunucu yok", "sunucusunun", () => s.SaveReminders(mail with { Host = "" }, ""));
        Refuses("465", "587", () => s.SaveReminders(mail with { Port = 465 }, ""));
        Refuses("şifre açık gitmez", "şifreli bağlantı", () => s.SaveReminders(mail with { User = "x" }, "gizli-deneme"));
        Refuses("hatırlatmasız mail", "hatırlatma açık", () => s.SaveReminders(mail with { Enabled = false }, ""));
        Refuses("mail günü yok", "en az bir gün", () => s.SaveReminders(mail with { MailDays = [] }, ""));
        Refuses("bildirim saati yok", "bildirim saati", () => s.SaveReminders(mail with { NoticeTimes = [] }, ""));
        Refuses("bildirim saati yanlış", "anlayamadım", () => ReminderSchedule.ParseTimes("09:00, 25"));
        Check("bildirim saatleri okunur", ReminderSchedule.Text(ReminderSchedule.ParseTimes("15, 9.30;14:00 9:30\n10")) == "09:30, 10:00, 14:00, 15:00");
        s.SaveReminders(mail with { NoticeTimes = [new(15, 0), new(9, 0), new(14, 0), new(10, 0), new(9, 0)], MailDays = [DayOfWeek.Wednesday, DayOfWeek.Monday] }, "");
        Check("ayar saklanır", s.Reminders is { MailDays: [DayOfWeek.Monday, DayOfWeek.Wednesday], Time: { Hour: 8, Minute: 30 } } saved
            && ReminderSchedule.Text(saved.NoticeTimes) == "09:00, 10:00, 14:00, 15:00" && s.GetNotice() is { Time.Hour: 9, Times.Count: 4 });

        // Masaüstü bildirimi: iş günleri her saatte bir kez; kaçan saat bilgisayar açılınca bir kez.
        IReadOnlyList<TimeOnly> times = [new(9, 0), new(10, 0), new(14, 0), new(15, 0)];
        var day0 = new DateTime(2026, 12, 14); // pazartesi
        Check("ilk saatten önce bildirim yok", !ReminderSchedule.NoticeDue(times, null, day0.AddHours(8.9)));
        Check("09:00'da bildirim", ReminderSchedule.NoticeDue(times, day0.AddDays(-3), day0.AddHours(9)));
        Check("aynı saatte ikinci kez yok", !ReminderSchedule.NoticeDue(times, day0.AddHours(9.02), day0.AddHours(9.9)));
        Check("10:00'da yine", ReminderSchedule.NoticeDue(times, day0.AddHours(9.02), day0.AddHours(10)));
        Check("kaçan saat açılınca bir kez", ReminderSchedule.NoticeDue(times, day0.AddHours(9), day0.AddHours(14.5))
            && !ReminderSchedule.NoticeDue(times, day0.AddHours(14.5), day0.AddHours(14.9)));
        Check("hafta sonu bildirim yok", !ReminderSchedule.NoticeDue(times, null, day0.AddDays(-2).AddHours(10)));
        var shown = 0;
        DateTime? last = null;
        for (var minute = 0; minute < 24 * 60; minute++)
            if (day0.AddMinutes(minute) is var at && ReminderSchedule.NoticeDue(times, last, at)) (shown, last) = (shown + 1, at);
        Check("günde 4 bildirim: " + shown, shown == 4);

        // Mail: yalnız seçilen günlerde, saatinde, bütün liste.
        Check("saati gelince mail", s.IsReminderDue);
        now = now.AddMinutes(-1);
        Check("saatinden önce mail yok", !s.IsReminderDue);
        now = now.AddMinutes(1).AddDays(1);
        Check("salı mail günü değil", !s.IsReminderDue);
        now = now.AddDays(4);
        Check("cumartesi mail yok", now.DayOfWeek == DayOfWeek.Saturday && !s.IsReminderDue);
        now = now.AddDays(-5);

        var open = s.GetEmployees().Sum(x => x.Exams.Count(e => e.State is ExamState.Overdue or ExamState.Soon));
        var first = await s.RunRemindersAsync();
        Check("pazartesi mail gider", first is { MailSent: true, MailError: "" } && first.Digest.Open.Count == open && open > 0);
        Check("aynı gün ikinci kez gitmez", !s.IsReminderDue);
        var got = server.Mails.Single();
        Check("yalnız sorumluya gider", got.To is ["sorumlu@deneme.test"]);
        Check("konuda ad yok: " + got.Subject, got.Subject.StartsWith("HastaTakip: ") && got.Subject.Contains("kişinin kontrolü gecikti") && !got.Subject.Contains("Örnek"));
        Check("mailde kimin neyi ne kadar geçti", got.Text.Contains("- Veli Örnek (Montaj): Muayene ") && got.Text.Contains("gün geçti")
            && got.Text.Contains("Aşağıdaki çalışanların kontrol süresi geçmiştir"));
        var people = first.Digest.Open.Where(x => x.DaysLeft < 0).Select(x => x.EmployeeId).Distinct().Count()
            + first.Digest.Open.Where(x => x.DaysLeft >= 0).Select(x => x.EmployeeId).Distinct().Count();
        Check("her kişi kendi bölümünde tek satır", got.Text.Split("\n=====\n")[0].Split('\n').Count(l => l.StartsWith("- ")) == people);
        Check("mailde TC, not ve engel yok", !got.Text.Contains(NewId(2)) && !got.Text.Contains("gizli not") && !got.Text.Contains("ngelli"));
        Check("ad html olarak çalışmaz", got.Text.Contains("&lt;Sorumlu&gt;"));

        var mailDays = new List<DayOfWeek>();
        for (var day = 1; day <= 14; day++)
        {
            now = now.AddDays(1);
            if (s.IsReminderDue && (await s.RunRemindersAsync()).MailSent) mailDays.Add(now.DayOfWeek);
        }
        Check("iki haftada yalnız pazartesi ve çarşamba: " + string.Join(",", mailDays),
            mailDays.SequenceEqual([DayOfWeek.Wednesday, DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Monday]));
        Check("her mail bütün liste", server.Mails.Count == 5 && server.Mails.All(m => m.Text.Contains("güncel listesi") && m.Text.Contains("- Veli Örnek")));

        // Kontrol yapılınca artık yazılmaz
        var due = DateOnly.FromDateTime(now).AddDays(10);
        s.RemoveExam(s.GetExams(ece).First(x => x.Type == ExamType.Vision).Id);
        s.AddExams([ece], [ExamType.Vision], due.AddDays(-1000), "");
        Check("yaklaşan listede", s.CollectReminders().Open.Any(x => x.EmployeeId == ece && x.Type == ExamType.Vision && x.DaysLeft == 10));
        s.AddExams([ece], [ExamType.Vision], DateOnly.FromDateTime(now), "");
        Check("yapılınca listeden çıkar", !s.CollectReminders().Open.Any(x => x.EmployeeId == ece && x.Type == ExamType.Vision));
        s.SetEmployeeActive(veli, false);
        Check("ayrılan yazılmaz", !s.CollectReminders().Open.Any(x => x.EmployeeId == veli));

        // Sunucu yokken: hata söylenir, sonraki mail gününde yeniden denenir
        s.SaveReminders(mail with { OwnerMail = "yeni@deneme.test", Port = 9 }, "");
        var failed = await s.RunRemindersAsync();
        Check("sunucu yok: " + failed.MailError, !failed.MailSent && failed.MailError.Contains("ulaşılamadı") && s.LastReminderText.Contains("gönderilemedi"));
        s.SaveReminders(mail with { OwnerMail = "yeni@deneme.test" }, "");
        var again = await s.RunRemindersAsync();
        Check("yeni sorumluya hepsi gider", again is { MailSent: true } && server.Mails[^1].To is ["yeni@deneme.test"]);
        await s.SendTestMailAsync();
        var test = server.Mails[^1];
        Check("deneme mailinde gönderen ve uydurma kişiler, gerçek kimse yok", test.Subject.Contains("test maili")
            && test.Text.Contains($"{s.CurrentUser!.FullName} tarafından test amaçlı") && test.Text.Contains("- Mehmet Deneme (Kesim): ")
            && test.Text.Contains("uydurma kişilerdir") && !test.Text.Contains("Örnek"));

        // Birden çok alıcı: tek mail, hepsine.
        s.SaveReminders(mail with { OwnerMail = "yeni@deneme.test; Iki@deneme.test\r\nyeni@deneme.test  uc@deneme.test" }, "");
        Check("adresler virgülle ve bir kez: " + s.Reminders.OwnerMail, s.Reminders.OwnerMail == "yeni@deneme.test, Iki@deneme.test, uc@deneme.test");
        await s.SendTestMailAsync();
        Check("deneme maili hepsine", server.Mails[^1].To is ["yeni@deneme.test", "Iki@deneme.test", "uc@deneme.test"]);
        var many = await s.RunRemindersAsync();
        Check("liste hepsine", many is { MailSent: true } && server.Mails[^1].To.Count == 3);

        s.SaveReminders(mail with { User = "gonderen", UseTls = true }, "gizli-deneme");
        Check("şifre kayıtlı", s.Reminders.HasPassword);
        s.SaveReminders(s.Reminders with { Time = new TimeOnly(9, 0) }, "");
        Check("boş şifre eskisini korur", s.Reminders is { HasPassword: true, Time.Hour: 9 });
        Check("kayıtta şifre yok", !s.GetAudit().Any(a => a.Detail.Contains("gizli-deneme")) && s.GetAudit().Any(a => a.User == "HastaTakip" && a.Action == "Hatırlatma maili gönderildi"));
        s.Logout();
        s.Login("hemsire", "yeni-deneme-sifre");
        Refuses("ayarı yalnız yönetici değiştirir", "yalnız yönetici", () => s.SaveReminders(mail, ""));
    }
    Check("mail şifresi dosyada açık durmaz", !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(folder, "hastatakip.db"))).Contains("gizli-deneme"));

    ImportChecks.Run(Check, Refuses, NewId);
    IsgChecks.Run(Check, Refuses, NewId);
    await ServerChecks.Run(Check, Refuses, NewId);

    using (var s = HealthService.OpenDemo(Path.Combine(folder, "randevu"), () => new DateTime(2026, 12, 17, 8, 0, 0)))
    {
        var day = s.Today.AddDays(3);
        var fresh = new Appointment { EmployeeId = 2, Day = day, Time = new(10, 0), Reason = "Periyodik muayene", Phone = " 214 " };
        IReadOnlyList<Appointment> On3() => s.GetAppointments(day, day);
        var first = s.SaveAppointment(fresh, false);
        Check("randevu yazıldı, ad karttan", On3().Single() is { State: AppointmentState.Waiting, Phone: "214", Version: 1 } a && a.Name == s.GetEmployee(2).Employee.FullName && a.Department.Length > 0);
        Refuses("aynı saat uyarır", HealthService.ClashHint, () => s.SaveAppointment(fresh with { EmployeeId = 3 }, false));
        var second = s.SaveAppointment(fresh with { EmployeeId = null, Name = "Deniz Aday" }, true);
        Check("ısrar edilirse aynı saate yazılır, listede olmayan da yazılır", On3().Count == 2 && On3().Any(x => x is { EmployeeId: null, Name: "Deniz Aday" }));
        Refuses("geçmiş gün", "Geçmiş", () => s.SaveAppointment(fresh with { Day = s.Today.AddDays(-1) }, false));
        Refuses("neden boş", "nedenini", () => s.SaveAppointment(fresh with { Reason = " " }, true));
        Refuses("ad boş", "adını", () => s.SaveAppointment(fresh with { EmployeeId = null }, true));
        Refuses("günü gelmeden geldi denmez", "gelmedi", () => s.SetAppointmentState(first, AppointmentState.Came));
        s.SetAppointmentState(second, AppointmentState.Cancelled);
        var read = On3().Single(x => x.Id == first);
        s.SaveAppointment(read with { Day = s.Today, Time = new(8, 30) }, false);
        Refuses("eski hâliyle yazılmaz", "başka biri", () => s.SaveAppointment(read with { Note = "x" }, false));
        s.SetAppointmentState(first, AppointmentState.Missed);
        IReadOnlyList<Appointment> All() => s.GetAppointments(s.Today.AddDays(-90), s.Today.AddDays(365));
        Check("gelmeyen aranacaklarda", AppointmentRules.ToCall(All(), s.Today).Any(x => x.Id == first) && !AppointmentRules.ToCall(All(), s.Today).Any(x => x.Id == second));
        s.SaveAppointment(fresh, false);
        Check("yeniden randevu verilince aranacaklardan çıkar", !AppointmentRules.ToCall(All(), s.Today).Any(x => x.Id == first));
        Check("bildirimde yalnız sayı ve saat", s.GetNotice().Lines[0] == "Bugün 3 randevu var, sıradaki 14:00");
        s.SetAbsence(1, AppointmentState.SickLeave);
        Check("çalışan raporlu", s.GetAbsences().Single(x => x.EmployeeId == 1) is { State: AppointmentState.SickLeave, CreatedBy: "demo" });
        s.SaveForm(s.NewForm(1));
        Check("yeni form işareti kaldırır", !s.GetAbsences().Any(x => x.EmployeeId == 1));
        Refuses("geçersiz işaret", "İzinli", () => s.SetAbsence(1, AppointmentState.Came));
        s.SetAppointmentState(s.GetAppointments(s.Today, s.Today).First(x => x.EmployeeId == 12).Id, AppointmentState.OnLeave);
        Check("bugünün randevusundaki izin çalışana da yazılır", s.GetAbsences().Any(x => x is { EmployeeId: 12, State: AppointmentState.OnLeave }));
        s.SetAppointmentState(s.GetAppointments(s.Today, s.Today).First(x => x.EmployeeId == 12).Id, AppointmentState.Waiting);
        Check("geri alınınca kalkar", !s.GetAbsences().Any(x => x.EmployeeId == 12));
        AppointmentState Of12() => s.GetAppointments(s.Today, s.Today).First(x => x.EmployeeId == 12).State;
        s.SetAbsence(12, AppointmentState.SickLeave);
        Check("formlardan raporlu: randevuda da raporlu", Of12() == AppointmentState.SickLeave);
        s.SetAbsence(12, AppointmentState.Referred);
        Check("değişince randevuda da değişir", Of12() == AppointmentState.Referred);
        s.SetAbsence(12, null);
        Check("kaldırınca randevu yeniden bekler", Of12() == AppointmentState.Waiting);
        s.SetAbsence(44, AppointmentState.OnLeave);
        var late = s.SaveAppointment(fresh with { EmployeeId = 44, Day = s.Today, Time = new(17, 0) }, false);
        Check("izinliye bugün verilen randevu da izinli görünür", s.GetAppointments(s.Today, s.Today).Single(x => x.Id == late).State == AppointmentState.OnLeave);
        s.SetAppointmentState(late, AppointmentState.Waiting);
        Check("randevudan geri alınınca çalışandan da kalkar", s.GetAbsences().All(x => x.EmployeeId != 44) && s.GetAppointments(s.Today, s.Today).Single(x => x.Id == late).State == AppointmentState.Waiting);
        var leave = s.SaveAppointment(fresh with { EmployeeId = 40, Time = new(11, 0) }, false);
        s.SetAppointmentState(leave, AppointmentState.OnLeave);
        Check("izinli önceden işaretlenir ve aranacaklarda", AppointmentRules.ToCall(All(), s.Today).Any(x => x.Id == leave));
        s.SetAppointmentState(leave, AppointmentState.Referred);
        Check("sevkli aranacaklarda değil", !AppointmentRules.ToCall(All(), s.Today).Any(x => x.Id == leave));
        s.RemoveAppointment(first);
        Check("silinen hiçbir listede yok, kaydı var", !All().Any(x => x.Id == first) && s.GetAudit().Any(x => x.Action == "Randevu silindi"));
        Refuses("silinen yeniden silinmez", "bulunamadı", () => s.RemoveAppointment(first));
        Check("işlem kaydı", s.GetAudit().Any(x => x.Action == "Randevu ertelendi" && x.Detail.EndsWith("08:30")));
    }

    string On(int y, int m, int d) => Holidays.Message(new DateOnly(y, m, d));
    Check("sıradan günde kutlama yok", On(2026, 12, 17) == "" && On(2026, 12, 30) == "" && On(2027, 1, 4) == "");
    Check("yılbaşından bir gün önce kutlar", On(2026, 12, 31) == "Yarın Yılbaşı. Yeni yılınız kutlu olsun! Sağlık, huzur ve mutluluk dolu bir yıl dileriz.");
    Check("tatil günü de kalır", On(2027, 1, 1).StartsWith("Yeni yılınız") && !On(2027, 1, 1).Contains("Yarın") && On(2027, 1, 2) == "");
    Check("bayram arefeden bir gün önce başlar", On(2027, 3, 4) == "" && On(2027, 3, 5).StartsWith("9 Mart Salı Ramazan Bayramı. Ramazan Bayramınız kutlu olsun!")
        && On(2027, 3, 8).StartsWith("Yarın Ramazan Bayramı. ") && On(2027, 3, 11).StartsWith("Ramazan Bayramınız kutlu olsun!") && On(2027, 3, 12) == "");
    Check("pazartesi tatili cuma günü kutlanır", On(2027, 8, 27) == "30 Ağustos Pazartesi Zafer Bayramı. 30 Ağustos Zafer Bayramımız kutlu olsun!");
    Check("demoda sıradaki tatil görünür", Holidays.Sample(new DateOnly(2026, 12, 17)) == On(2026, 12, 31));

    using (var s = HealthService.OpenDemo(Path.Combine(folder, "demo"), () => now))
    {
        Check("demo dolu", s.GetEmployees().Count == 64 && s.GetEmployees().Any(x => x.Exams.Any(e => e.State == ExamState.Overdue)));
        Check("demoda Ayşe Hayali'nin vesikalığı", s.GetEmployee(1).Employee.FullName == "Ayşe Hayali" && s.GetPhoto(1) is { Length: > 5000 } && s.GetForms(1).Count == 2);
    }
}
finally { Directory.Delete(folder, recursive: true); }

Console.WriteLine($"{count - failures}/{count} denetim geçti.");
return failures == 0 ? 0 : 1;
