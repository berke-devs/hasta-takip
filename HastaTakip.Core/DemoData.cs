using HastaTakip.Core.Data;

namespace HastaTakip.Core;

/// <summary>Uydurma çalışanlar. TC numaraları bilerek 0 ile başlar: gerçek bir numara 0 ile başlayamaz, kimseyle çakışmaz.</summary>
internal static class DemoData
{
    private static readonly string[] Women = ["Ayşe", "Elif", "Zeynep", "Fatma", "Merve", "Derya", "Gülşen", "Selin", "Hatice", "İrem", "Özge", "Şule"];
    private static readonly string[] Men =
        ["Ahmet", "Mehmet", "Mustafa", "Emre", "Burak", "Hüseyin", "Serkan", "Okan", "İsmail", "Uğur", "Çağrı", "Volkan", "Tolga", "Yusuf"];
    private static readonly string[] Surnames =
        ["Örnek", "Deneme", "Sahte", "Uydurma", "Misal", "Temsili", "Kurgu", "Taslak", "Numune", "Hayali", "Sanal", "Prova"];
    private static readonly string[] Notes =
        ["Hekim yıllık tansiyon kontrolü istedi.", "Gözlük kullanıyor.", "Astım; toz ortamında maske.", "Bel fıtığı ameliyatı (2021), ağır kaldırmasın.", "Yurt dışından geldi, pasaport no ile kayıtlı."];

    public static void Fill(HealthService service, SqliteDatabase db)
    {
        var random = new Random(14);
        var departments = service.GetDepartments();
        var today = service.Today;
        db.InTransaction(() =>
        {
            for (var i = 0; i < 64; i++)
            {
                var female = random.Next(3) == 0;
                var names = female ? Women : Men;
                var collar = random.Next(10) < 7 ? Collar.Blue : Collar.White;
                var pool = departments.Where(d => d.Collar == collar).ToList();
                var department = pool[random.Next(pool.Count)];
                var newHire = random.Next(9) == 0;
                var employee = new Employee
                {
                    Gender = female ? Gender.Female : Gender.Male, Collar = collar, NewHire = newHire, Disabled = !newHire && random.Next(14) == 0,
                    WorksAtHeight = department.Name is "Bakım Onarım" or "Elektrik" or "Depo",
                };
                var id = db.Insert(
                    """
                    INSERT INTO employee (first_name, last_name, national_id, gender, collar, department_id, hire_date, disabled, new_hire, works_at_height)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                    """,
                    names[i % names.Length], Surnames[random.Next(Surnames.Length)], $"0{i + 1:0000000000}", employee.Gender, collar, department.Id,
                    today.AddDays(newHire ? -random.Next(10, 110) : -random.Next(400, 5000)), employee.Disabled, newHire, employee.WorksAtHeight);
                if (i % 6 == 2) db.Execute("UPDATE employee SET note = ? WHERE id = ?", Notes[i / 6 % Notes.Length], id);

                foreach (var type in Labels.ExamTypes)
                {
                    if (type == ExamType.WorkAtHeight && !employee.WorksAtHeight) continue;
                    if (random.Next(12) == 0) continue; // hiç yapılmamış
                    var period = service.Rules.PeriodDays(employee, type) is > 0 and var days ? days : 400;
                    // Çoğu zamanında, bir bölümü yaklaşan ya da geçmiş.
                    var ago = random.Next(8) switch
                    {
                        0 => period + random.Next(3, 90),
                        1 => period - random.Next(0, 30),
                        _ => random.Next(5, period - 31),
                    };
                    for (var date = today.AddDays(-ago); date > today.AddDays(-1500); date = date.AddDays(-period))
                        db.Execute("INSERT INTO exam (employee_id, type, exam_date, created_by, created_at) VALUES (?, ?, ?, 'demo', ?)",
                            id, type, date, date.ToDateTime(new TimeOnly(10, 30)));
                }
            }

            // Birkaç kişinin grafisi dışarıdan istenmiş, sonucu bekleniyor.
            db.Execute("INSERT INTO exam_request (employee_id, type, requested_on, created_by, created_at) SELECT id, ?, ?, 'demo', ? FROM employee WHERE id % 13 = 1",
                Labels.Outside, today.AddDays(-6), today.AddDays(-6).ToDateTime(new TimeOnly(10, 30)));
        });

        // İlk kişinin (Ayşe Hayali) doldurulmuş muayene formu: PDF çıktısı denemesi için.
        var form = service.NewForm(1);
        var values = new Dictionary<string, string>(form.Values)
        {
            ["dogum"] = "Merkez / 01.01.1990", ["egitim"] = "Lise", ["medeni"] = "Evli", ["cocuk"] = "2", ["adres"] = "Örnek Mahallesi Deneme Sokak No:1 Merkez / İstanbul",
            ["tel"] = "0555 000 00 00", ["meslek"] = "Teknisyen", ["yaptigi_is"] = "Makine operatörü", ["once1_iskolu"] = "İmalat", ["once1_is"] = "Operatör",
            ["once1_tarih"] = "2012 - 2016", ["kan_grubu"] = "A Rh+", ["kronik"] = "Yok", ["soy_anne"] = "Hipertansiyon", ["soy_baba"] = "Diyabet",
            ["soy_kardes"] = "Yok", ["soy_cocuk"] = "Yok", ["sigara_yil"] = "10", ["sigara_adet"] = "15", ["an_ameliyat_not"] = "Apandisit (2015)",
            ["fm_ta"] = "120/80", ["fm_nb"] = "76", [Ek2.Height] = "175", [Ek2.Weight] = "80", [Ek2.Bmi] = Ek2.BodyMassIndex("175", "80"), ["lab_kan"] = "Normal",
            ["lab_idrar"] = "Normal", ["lab_sft"] = "Normal", [Ek2.Conditions] = "GECE ÇALIŞABİLİR, GÜRÜLTÜLÜ ALANDA ÇALIŞABİLİR, YÜKSEKTE ÇALIŞAMAZ", [Ek2.Doctor] = "Dr. Deneme Hekim",
        };
        foreach (var f in Ek2.Vaccines) values[f.Key] = f.Key is "asi_tetanoz1" or "asi_tetanoz2" ? Ek2.Have : Ek2.HaveNot;
        foreach (var f in Ek2.Answers) values[f.Key] = f.Key is Ek2.Smoking or "an_ameliyat" ? Ek2.Yes : Ek2.No;
        foreach (var f in Ek2.Physical) values[f.Key] = Ek2.Normal;
        // Bir yıl önceki formu da var: "Önceki muayeneden doldur" demoda görünsün.
        service.SaveForm(form with { Date = today.AddDays(-385), Values = new Dictionary<string, string>(values) { ["fm_ta"] = "125/80", [Ek2.Weight] = "78", [Ek2.Bmi] = Ek2.BodyMassIndex("175", "78") } });
        service.SaveForm(form with { Date = today.AddDays(-20), Values = values });

        // Bugünün randevuları, yarından birkaç tane, dünden gelmeyen biri.
        (int Day, string Time, long? Person, string Name, string Reason, string Phone, AppointmentState State)[] appointments =
        [
            (0, "09:00", 5, "", "Periyodik muayene", "", AppointmentState.Came), (0, "09:30", 9, "", "İşitme testi", "214", AppointmentState.Missed),
            (0, "10:30", 1, "", "Şikâyet / rahatsızlık", "0555 000 00 00", AppointmentState.Came), (0, "14:00", 12, "", "Periyodik muayene", "", AppointmentState.Waiting),
            (0, "15:30", null, "Deniz Aday", "İşe giriş muayenesi", "0555 111 11 11", AppointmentState.Waiting), (0, "16:00", 20, "", "Görme muayenesi", "118", AppointmentState.Waiting),
            (1, "09:00", 23, "", "Periyodik muayene", "", AppointmentState.Waiting), (1, "11:00", 31, "", "İşe dönüş", "", AppointmentState.Waiting), (0, "11:00", 25, "", "Periyodik muayene", "", AppointmentState.OnLeave),
            (0, "11:30", 28, "", "Akciğer grafisi", "", AppointmentState.SickLeave), (0, "13:00", 33, "", "Şikâyet / rahatsızlık", "", AppointmentState.Referred),
            (-1, "13:30", 17, "", "Periyodik muayene", "305", AppointmentState.Missed),
        ];
        foreach (var (day, time, person, name, reason, phone, state) in appointments)
            db.Execute(
                """
                INSERT INTO appointment (employee_id, name, day, time, reason, phone, note, state, version, created_by, created_at, updated_by, updated_at)
                VALUES (?, ?, ?, ?, ?, ?, '', ?, 1, 'demo', ?, 'demo', ?)
                """,
                person, name, today.AddDays(day), time, reason, phone, state, today.AddDays(-2).ToDateTime(new(10, 0)), today.AddDays(-2).ToDateTime(new(10, 0)));

        // Süzgeçler denensin diye birkaç kişinin kısa formu; izinli, raporlu ve sevkliler her ekranda aynı görünsün.
        long[] others = [5, 9, 12, 20, 25, 28, 33];
        foreach (var (id, i) in others.Select((id, i) => (id, i)))
            service.SaveForm(service.NewForm(id) with
            {
                Date = today.AddDays(-30 * i - 5),
                Values = new Dictionary<string, string> { ["kan_grubu"] = i % 2 == 0 ? "0 Rh+" : "B Rh+", ["fm_ta"] = "120/80", [Ek2.Smoking] = Ek2.No, [Ek2.Alcohol] = Ek2.No, [Ek2.Doctor] = "Dr. Deneme Hekim" },
            });
        service.SetAbsence(25, AppointmentState.OnLeave);
        service.SetAbsence(28, AppointmentState.SickLeave);
        service.SetAbsence(33, AppointmentState.Referred);

        // Aynı kişinin (Ayşe Hayali) vesikalığı: çizilmiş bir resim, formun ve özetin PDF'inde sağ üstte görünür.
        using var stream = typeof(DemoData).Assembly.GetManifestResourceStream("demo-vesikalik.jpg")!;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        service.SetPhoto(1, buffer.ToArray());
    }
}
