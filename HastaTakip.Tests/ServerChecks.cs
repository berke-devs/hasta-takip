using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using HastaTakip.Core;
using HastaTakip.Core.Import;
using HastaTakip.Core.Remote;
using HastaTakip.Server;
using Microsoft.Extensions.Hosting;

/// <summary>Sunucuyu bu bilgisayarda, geçici bir klasörde gerçekten çalıştırır ve istemciyle konuşturur.</summary>
internal static class ServerChecks
{
    private const string AdminPassword = "deneme-yonetici", NursePassword = "deneme-saglik", ViewerPassword = "deneme-izleyici";

    public static async Task Run(Action<string, bool> check, Action<string, string, Action> refuses, Func<int, string> newId)
    {
        var folder = Path.Combine(Path.GetTempPath(), "HastaTakip-Sunucu-" + Guid.NewGuid().ToString("N"));
        var options = new ServerOptions(folder, 16270, 16271);
        try
        {
            var app = ServerHost.Create(options);
            await app.StartAsync();
            var fingerprint = Wire.Fingerprint(X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(options.DataFolder, "sunucu.pfx"), null));
            var address = new ServerAddress("https://127.0.0.1:16271", fingerprint);

            using var admin = new RemoteHealthService(address);
            check("sunucuda henüz kullanıcı yok", admin.NeedsFirstUser);
            refuses("girişsiz okunmaz", "Oturumunuz kapandı", () => admin.GetEmployees());
            refuses("kullanıcısız giriş olmaz", "yanlış", () => admin.Login("deneme", AdminPassword));

            refuses("ilk yöneticide kısa şifre", "en az 8", () => admin.CreateFirstUser("deneme", "Deneme Yönetici", "kisa"));
            admin.CreateFirstUser("Deneme", "Deneme Yönetici", AdminPassword);
            check("ilk yönetici açıldı ve girdi", admin.CurrentUser is { Role: Role.Admin, Username: "deneme" } && !admin.NeedsFirstUser);
            refuses("ikinci kez ilk yönetici açılmaz", "zaten", () => new RemoteHealthService(address).CreateFirstUser("sahte", "Sahte", AdminPassword));
            admin.Login("deneme", AdminPassword);
            check("son giriş görünür", admin.GetUsers().Single().LastLogin?.Date == DateTime.Today);

            using (var stranger = new RemoteHealthService(address with { Fingerprint = new string('0', 64) }))
                refuses("parmak izi tutmayan sunucuya bağlanmaz", "doğrulanamadı", () => stranger.Login("deneme", AdminPassword));

            admin.SaveUser(new AppUser(0, "saglik", "Deneme Sağlık", Role.Health, true), NursePassword);
            admin.SaveUser(new AppUser(0, "izleyici", "Deneme İzleyici", Role.Viewer, true), ViewerPassword);
            using var nurse = new RemoteHealthService(address);
            refuses("yanlış şifre", "yanlış", () => nurse.Login("saglik", "yanlis-sifre"));
            nurse.Login("saglik", NursePassword);
            using var viewer = new RemoteHealthService(address);
            viewer.Login("izleyici", ViewerPassword);

            // Bütün alanlar gidip aynı gelmeli
            var department = admin.GetDepartments().First(d => d.Collar == Collar.Blue);
            var last = admin.Today.AddDays(-800);
            var input = new Employee
            {
                FirstName = "İğde", LastName = "Örnek", NationalId = newId(50), Gender = Gender.Male, Collar = Collar.Blue, DepartmentId = department.Id,
                HireDate = new DateOnly(2020, 2, 29), Note = "gizli not \"ş\"", NewHire = false, Disabled = false, WorksAtHeight = true, VisionDays = 30,
            };
            var id = nurse.SaveEmployee(input, new Dictionary<ExamType, DateOnly> { [ExamType.General] = last });
            var read = nurse.GetEmployee(id);
            check("alanlar eksiksiz gidip geldi", read.Employee == input with { Id = id, DepartmentName = department.Name, VisionCare = department.VisionCare });
            var formId = nurse.SaveForm(nurse.NewForm(id) with { Values = new Dictionary<string, string> { ["kan_grubu"] = "A Rh+", [Ek2.Smoking] = Ek2.No } });
            check("muayene formu gidip geldi", nurse.GetForms(id).Single() is { Version: 1 } form && form.Id == formId && form["kan_grubu"] == "A Rh+" && form[Ek2.Name] == "İğde Örnek");
            refuses("izleyici muayene formunu görmez", "yetkiniz yok", () => viewer.GetForms(id));
            var visit = nurse.SaveAppointment(new Appointment { EmployeeId = id, Day = nurse.Today, Time = new(13, 45), Reason = "İşe dönüş", Note = "ş" }, false);
            nurse.SetAppointmentState(visit, AppointmentState.Came);
            check("randevu ağdan gidip geldi", admin.GetAppointments(nurse.Today, nurse.Today).Single() is { Name: "İğde Örnek", Time: { Hour: 13, Minute: 45 }, State: AppointmentState.Came, Note: "ş" });
            refuses("aynı saat uyarısı ağdan", HealthService.ClashHint, () => { var n = new Appointment { EmployeeId = id, Day = nurse.Today.AddDays(1), Time = new(9, 0), Reason = "Diğer" }; nurse.SaveAppointment(n, false); nurse.SaveAppointment(n, false); });
            refuses("izleyici randevu silemez", "yetkiniz yok", () => viewer.RemoveAppointment(visit));
            nurse.SetAbsence(id, AppointmentState.Referred);
            check("sevkli işareti ağdan", admin.GetAbsences().Single() is { State: AppointmentState.Referred } absence && absence.EmployeeId == id);
            nurse.SetAbsence(id, null);
            check("işaret ağdan kalkar", admin.GetAbsences().Count == 0);
            refuses("izleyici işaretleri görmez", "yetkiniz yok", () => viewer.GetAbsences());
            nurse.RemoveAppointment(visit);
            check("randevu ağdan silinir", admin.GetAppointments(nurse.Today, nurse.Today).Count == 0);
            refuses("izleyici randevuları görmez", "yetkiniz yok", () => viewer.GetAppointments(viewer.Today, viewer.Today));
            nurse.SetPhoto(id, [0x89, 0x50, 0x4E, 0x47, 9]);
            check("vesikalık ağdan gidip geldi", nurse.GetPhoto(id) is [0x89, 0x50, 0x4E, 0x47, 9]);
            refuses("izleyici vesikalığı görmez", "yetkiniz yok", () => viewer.GetPhoto(id));
            check("bildirimler ağdan gelir", viewer.GetNotices() is { } seenNotices && seenNotices.All(n => !n.IsRead));
            check("hesap sunucuda aynı", read[ExamType.General] is { State: ExamState.Overdue, DaysLeft: -70 } && read[ExamType.Vision].State == ExamState.Missing);
            var seen = viewer.GetEmployee(id);
            check("izleyici TC ve notu ağdan da almaz", seen.Employee is { NationalId: "", Note: "", Disabled: false } && seen[ExamType.General].DaysLeft == -70);

            // Yetki ağdan aşılamaz
            refuses("izleyici yazamaz", "yetkiniz yok", () => viewer.AddExams([id], [ExamType.Vision], viewer.Today, ""));
            refuses("izleyici isteyemez", "yetkiniz yok", () => viewer.RequestExams([id], ExamType.ChestXray, null));
            check("istek ağdan gider", nurse.RequestExams([id], ExamType.ChestXray, null) == 1 && viewer.GetEmployee(id)[ExamType.ChestXray] is { State: ExamState.Requested, RequestedOn: null });
            nurse.CancelRequest(id, ExamType.ChestXray);
            check("istek ağdan kalkar", viewer.GetEmployee(id)[ExamType.ChestXray].State == ExamState.Missing);
            refuses("sağlık personeli kullanıcı açamaz", "yalnız yönetici", () => nurse.SaveUser(new AppUser(0, "yeni", "Yeni", Role.Admin, true), AdminPassword));
            refuses("sağlık personeli mail ayarını göremez", "yalnız yönetici", () => nurse.GetReminders());
            refuses("izleyici kayıtları göremez", "yalnız yönetici", () => viewer.GetAudit());
            refuses("izleyici yedek alamaz", "yalnız yönetici", () => viewer.Backup(folder));
            refuses("geçersiz kontrol türü", "Kontrolü seçin", () => nurse.AddExams([id], [(ExamType)99], nurse.Today, ""));
            refuses("olmayan çalışan", "bulunamadı", () => nurse.AddExams([99999], [ExamType.Vision], nurse.Today, ""));
            nurse.AddExams([id], [ExamType.Hearing], nurse.Today.AddDays(-2), "", null, "İşe dönüş");
            check("neden ağdan gelir", viewer.GetExams(id).Any(x => x.Reason == "İşe dönüş"));

            // Excel aktarma: tabloyu istemci okur, sunucu yazar
            var sheet = Path.Combine(folder, "tablo.xlsx");
            ImportChecks.WriteSheet(sheet, ImportChecks.Sample(admin.Today, newId));
            var people = EmployeeSheet.Read(sheet, admin.Rules, admin.Today).People;
            refuses("sağlık personeli aktaramaz", "yalnız yönetici", () => nurse.ImportEmployees(people));
            check("sunucuya aktarıldı", admin.ImportEmployees(people) is { People: 9, Departments: 2 } && nurse.GetEmployees().Count == 10);
            check("aktarılan sonraki tarih ağdan da gelir", nurse.GetExams(nurse.GetEmployees().Single(x => x.Employee.FirstName == "İğde Işık").Employee.Id).Count(x => x.Next is not null) == 2);
            // İSG programı aktarma: dosyayı istemci okur, sunucu yazar
            var sampleId = nurse.GetEmployees().Single(x => x.Employee.NationalId == newId(901)).Employee.Id;
            var isgPeople = IsgFile.Read(IsgChecks.WriteFile(folder,
                IsgChecks.Person(7, newId(901), "Ayşe Örnek", IsgChecks.PhotoA, IsgChecks.Form(admin.Today.AddDays(-10), "Periyodik", 77, limits: ["GECE ÇALIŞABİLİR"]))));
            refuses("sağlık personeli İSG programı aktaramaz", "yalnız yönetici", () => nurse.PreviewIsg([.. isgPeople.Select(p => p.Key)]));
            check("İSG programı önizlemesi ağdan", admin.PreviewIsg([.. isgPeople.Select(p => p.Key)]) is { Matched: 1, Forms: 1, Exams: 1, Photos: 1 });
            check("İSG programı sunucuya aktarıldı", admin.ImportIsg(isgPeople, true) is { People: 1, Forms: 1, Photos: 1 }
                && nurse.GetForms(sampleId).Single()[Ek2.Conditions] == "GECE ÇALIŞABİLİR" && nurse.GetPhoto(sampleId)!.SequenceEqual(IsgChecks.PhotoA));
            check("hekimin tarihi ağdan",nurse.AddExams([id], [ExamType.WorkAtHeight], nurse.Today, "", nurse.Today.AddDays(90)) == 1 && nurse.GetEmployee(id)[ExamType.WorkAtHeight].DaysLeft == 90);

            // İki kişi aynı kart
            var mine = nurse.GetEmployee(id).Employee;
            var hers = admin.GetEmployee(id).Employee;
            admin.SaveEmployee(hers with { Note = "yönetici yazdı" }, null, hers);
            refuses("başkasının değişikliği ezilmez", "başka biri", () => nurse.SaveEmployee(mine with { LastName = "Yeni" }, null, mine));
            check("ezilmedi", nurse.GetEmployee(id).Employee is { Note: "yönetici yazdı", LastName: "Örnek" });

            // Değişiklik numarası: yazınca artar, giriş çıkışla artmaz
            var stamp = viewer.GetChangeStamp();
            using (var other = new RemoteHealthService(address)) { other.Login("saglik", NursePassword); other.Logout(); }
            check("giriş liste yeniletmez", viewer.GetChangeStamp() == stamp);
            check("kontrol eklendi", nurse.AddExams([id], [ExamType.General, ExamType.Vision], nurse.Today, "not") == 2 && viewer.GetChangeStamp() > stamp);

            // Aynı anda çok istek
            Parallel.For(0, 24, i => (i % 2 == 0 ? (IHealthService)nurse : admin).GetEmployees(includeLeft: true));
            Parallel.For(0, 12, i => (i % 2 == 0 ? nurse : admin).AddExams([id], [ExamType.Hearing], admin.Today.AddDays(-i), ""));
            check("aynı anda yazılanların hepsi duruyor", admin.GetExams(id).Count(x => x.Type == ExamType.Hearing) == 12);

            // Yönetici kullanıcıyı kapatınca açık oturumu hemen biter; yetkisi düşünce hemen düşer
            var user = admin.GetUsers().First(u => u.Username == "saglik");
            admin.SaveUser(user with { Role = Role.Viewer }, "");
            refuses("yetki hemen düşer", "yetkiniz yok", () => nurse.RemoveExam(nurse.GetExams(id)[0].Id));
            admin.SaveUser(user with { Active = false }, "");
            refuses("kapatılan kullanıcı hemen atılır", "Oturumunuz kapandı", () => nurse.GetEmployees());

            // Süreler, hatırlatma, bildirim
            admin.SaveRules(admin.Rules with { GeneralMale = 100 });
            check("süre herkese geçer", viewer.Rules.GeneralMale == 100);
            refuses("anahtarsız bildirim yok", "geçersiz", () => viewer.GetNotice("yanlis"));
            var key = viewer.GetNoticeKey();
            admin.SaveReminders(admin.GetReminders() with { Enabled = true, NoticeTimes = [new(13, 0), new(7, 15)] }, "");
            using (var silent = new RemoteHealthService(address))
                check("anahtarla yalnız sayılar", silent.GetNotice(key) is { Enabled: true, Time: { Hour: 7, Minute: 15 }, Times: [{ Hour: 7 }, { Hour: 13 }] } n && !string.Concat(n.Lines).Contains("Örnek"));

            // Yedek: açılabilir bir dosya, sunucuda artık bırakmaz
            var target = Directory.CreateDirectory(Path.Combine(folder, "hedef")).FullName;
            var copy = admin.Backup(target);
            var restored = Directory.CreateDirectory(Path.Combine(folder, "geri")).FullName;
            File.Copy(copy, Path.Combine(restored, HealthService.FileName));
            using (var local = HealthService.Open(restored))
            {
                local.Login("deneme", AdminPassword);
                check("sunucudan inen yedek açılıyor", local.GetEmployee(id).Employee.FirstName == "İğde");
            }
            check("sunucuda geçici yedek kalmadı", Directory.GetFiles(options.DataFolder, "gecici-*").Length == 0);

            // Kapılar
            using var plain = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:16270") };
            check("kurulum dosyası yokken sayfa söyler", (await plain.GetStringAsync("/")).Contains("<p >Kurulum dosyası henüz"));
            File.WriteAllText(Path.Combine(options.PackageFolder, ServerHost.SetupFile), "deneme");
            File.WriteAllText(Path.Combine(options.PackageFolder, "releases.win.json"), "{}");
            check("kurulum dosyası iner", await plain.GetStringAsync("/" + ServerHost.SetupFile) == "deneme" && (await plain.GetStringAsync("/")).Contains("<div >"));
            check("şifresiz kapıdan veri çıkmaz", (await plain.PostAsJsonAsync("/api/Hello", Array.Empty<object>())).StatusCode == HttpStatusCode.NotFound
                && (await plain.GetAsync("/guncelleme/releases.win.json")).StatusCode == HttpStatusCode.NotFound);
            using var secure = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, c, _, _) => address.Accepts(c) }) { BaseAddress = new Uri(address.Url) };
            check("güncelleme listesi şifreli kapıdan", await secure.GetStringAsync("/guncelleme/releases.win.json") == "{}");
            foreach (var path in new[] { "/guncelleme/../Veri/hastatakip.db", "/guncelleme/%2e%2e/Veri/hastatakip.db", "/guncelleme/..%5CVeri%5Chastatakip.db", "/Veri/hastatakip.db" })
                check("veri dosyası indirilemez: " + path, (await secure.GetAsync(path)).StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest);
            check("sürümü eski istemci", (int)(await secure.PostAsJsonAsync("/api/Hello", Array.Empty<object>())).StatusCode == Wire.ClientTooOld);

            // Sunucu yeniden başlar: kayıtlar ve sertifika aynı, oturumlar düşer
            await app.StopAsync();
            await app.DisposeAsync();
            refuses("sunucu kapalı", "ulaşılamadı", () => admin.GetEmployees());
            app = ServerHost.Create(options);
            await app.StartAsync();
            check("yeniden başlayınca oturum sürer", admin.GetEmployee(id).Employee.FirstName == "İğde" && admin.CurrentUser is { Username: "deneme" });
            // Açıkken şifresi değişen: bir kez dener, sonra hesabını kilitleyene dek uğraşmaz
            viewer.ChangeMyPassword(ViewerPassword, "yepyeni-sifre");
            check("kendi şifresini değiştirince oturum sürer", viewer.GetEmployees().Count > 0);
            admin.SaveUser(admin.GetUsers().First(u => u.Username == viewer.CurrentUser!.Username), "baska-bir-sifre");
            refuses("şifresi yenilenenin açık oturumu hemen biter", "Oturumunuz kapandı", () => viewer.GetEmployees());
            check("yöneticinin oturumu sürer", admin.GetUsers().Count > 0);
            await app.StopAsync();
            await app.DisposeAsync();
            app = ServerHost.Create(options);
            await app.StartAsync();
            for (var i = 0; i < 12; i++) refuses("şifresi değişenin oturumu biter", "Oturumunuz kapandı", () => viewer.GetEmployees());
            viewer.Login("izleyici", "baska-bir-sifre");
            check("hesabı kilitlenmedi", viewer.CurrentUser is not null);
            admin.Logout();
            await app.StopAsync();
            await app.DisposeAsync();

            var log = Path.Combine(options.DataFolder, "hata.txt");
            check("sunucu hata yazmadı" + (File.Exists(log) ? ": " + File.ReadAllText(log)[..Math.Min(900, (int)new FileInfo(log).Length)] : ""), !File.Exists(log));
        }
        catch (Exception e) { check("sunucu denetimi yarıda kaldı: " + e, false); }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException e) { check("sunucu klasörü bıraktı: " + e.Message, false); }
        }
    }
}
