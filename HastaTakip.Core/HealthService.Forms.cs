using System.Text.Json;

namespace HastaTakip.Core;

/// <summary>Muayene formları (EK-2). İçlerinde sağlık bilgisi var: izleyici göremez, işlem kaydına yalnız tarih yazılır.</summary>
public sealed partial class HealthService
{
    private const int MaxFieldLength = 500;

    private const string FormSql =
        """
        SELECT f.id, f.employee_id, f.form_date, f.data, f.version, COALESCE(u.full_name, f.updated_by), f.updated_at
        FROM medical_form f LEFT JOIN app_user u ON u.username = f.updated_by
        """;

    private static MedicalForm ReadForm(Data.SqliteDatabase.SqliteRow r) =>
        new(r.Long(0), r.Long(1), r.Date(2), ReadValues(r.Text(3)), r.Int(4), r.Text(5), r.Time(6));

    public IReadOnlyList<MedicalForm> GetForms(long employeeId)
    {
        RequireWrite();
        return _db.Query(FormSql + " WHERE f.employee_id = ? AND f.removed_at IS NULL ORDER BY f.form_date DESC, f.id DESC", ReadForm, employeeId);
    }

    /// <summary>Herkesin formları, en yenisi başta: "Muayene formları" sayfasının tablosu.</summary>
    public IReadOnlyList<MedicalForm> GetAllForms()
    {
        RequireWrite();
        return _db.Query(FormSql + " WHERE f.removed_at IS NULL ORDER BY f.form_date DESC, f.id DESC", ReadForm);
    }

    /// <summary>
    /// Kaydedilmemiş yeni form: kişisel bilgiler kişinin önceki formundan, işyeri ve hekim herkesin son formundan, akciğer grafisi ve
    /// işitme testi tarihleri kontrol kayıtlarından gelir. Numara 0 ise henüz kaydedilmemiş yeni çalışanın formudur: yalnız işyeri ve hekim gelir.
    /// </summary>
    public MedicalForm NewForm(long employeeId)
    {
        RequireWrite();
        var values = new Dictionary<string, string>(Ek2.DefaultWorkplace);
        // Her alan, onu dolu olan en yeni formdan: işyeri yazılmamış (İSG programından gelen) bir form öbürlerini boşaltmasın.
        var recent = _db.Query("SELECT data FROM medical_form WHERE removed_at IS NULL ORDER BY form_date DESC, id DESC LIMIT 200", r => ReadValues(r.Text(0)));
        foreach (var key in Ek2.SharedKeys)
            if (recent.Select(f => f.GetValueOrDefault(key, "")).FirstOrDefault(v => v.Length > 0) is { } value) values[key] = value;
        if (employeeId == 0) return new MedicalForm(0, 0, Today, values.Where(x => x.Value.Length > 0).ToDictionary());

        var person = GetEmployee(employeeId);
        if (GetForms(employeeId).FirstOrDefault() is { } own)
            foreach (var key in Ek2.PersonalKeys) values[key] = own[key];
        if (person[ExamType.ChestXray].Last is { } xray) values[Ek2.Xray] = Format(xray);
        if (person[ExamType.Hearing].Last is { } hearing) values[Ek2.Audiometry] = Format(hearing);
        values[Ek2.FitFor] = person.Employee.DepartmentName.ToUpper(TurkishText.Culture);
        AddCard(values, person.Employee);
        return new MedicalForm(0, employeeId, Today, values.Where(x => x.Value.Length > 0).ToDictionary());
    }

    /// <summary>Yeni formu (Id 0) ekler ya da kayıtlıyı günceller; formun numarasını döner.</summary>
    public long SaveForm(MedicalForm input)
    {
        RequireWrite();
        var person = GetEmployee(input.EmployeeId).Employee;
        if (input.Date > Today) throw new UserException("Form tarihi bugünden ileri olamaz.");
        if (input.Date.Year < 1970) throw new UserException("Form tarihini denetleyin.");
        var values = new Dictionary<string, string>();
        foreach (var (key, raw) in input.Values)
        {
            var value = (raw ?? "").Trim();
            if (!Ek2.Keys.Contains(key) || value.Length == 0) continue;
            if (value.Length > MaxFieldLength) throw new UserException($"Bir alana en çok {MaxFieldLength} harf yazılabilir.");
            values[key] = value;
        }
        AddCard(values, person);
        var data = JsonSerializer.Serialize(values);

        var id = input.Id;
        _db.InTransaction(() =>
        {
            if (id == 0)
            {
                id = _db.Insert(
                    "INSERT INTO medical_form (employee_id, form_date, data, version, created_by, created_at, updated_by, updated_at) VALUES (?, ?, ?, 1, ?, ?, ?, ?)",
                    person.Id, input.Date, data, CurrentUser!.Username, _now(), CurrentUser.Username, _now());
                Log("Muayene formu eklendi", person.FullName, Format(input.Date));
                // Yeni muayenesi yapıldı: izinli, raporlu ya da sevkli işareti kendiliğinden kalkar.
                if (GetAbsences().Any(a => a.EmployeeId == person.Id && input.Date >= a.Since)) SetAbsence(person.Id, null);
                return;
            }
            var saved = _db.Query("SELECT employee_id, version FROM medical_form WHERE id = ? AND removed_at IS NULL", r => (Employee: r.Long(0), Version: r.Int(1)), id);
            if (saved.Count == 0 || saved[0].Employee != person.Id) throw new UserException("Form bulunamadı. Pencereyi kapatıp yeniden açın.");
            if (saved[0].Version != input.Version)
                throw new UserException("Siz form açıkken başka biri bu formu değiştirdi. Pencereyi kapatıp yeniden açın, sonra değişikliğinizi yapın.");
            _db.Execute("UPDATE medical_form SET form_date = ?, data = ?, version = version + 1, updated_by = ?, updated_at = ? WHERE id = ?",
                input.Date, data, CurrentUser!.Username, _now(), id);
            Log("Muayene formu değiştirildi", person.FullName, Format(input.Date));
        });
        return id;
    }

    /// <summary>Yanlış açılan formu listeden çıkarır; kayıt veritabanında "kaldırıldı" olarak kalır.</summary>
    public void RemoveForm(long formId)
    {
        RequireWrite();
        var found = _db.Query(
            "SELECT f.form_date, e.first_name || ' ' || e.last_name FROM medical_form f JOIN employee e ON e.id = f.employee_id WHERE f.id = ? AND f.removed_at IS NULL",
            r => (Date: r.Date(0), Name: r.Text(1)), formId);
        if (found.Count == 0) throw new UserException("Form bulunamadı.");
        _db.InTransaction(() =>
        {
            _db.Execute("UPDATE medical_form SET removed_by = ?, removed_at = ? WHERE id = ?", CurrentUser!.Username, _now(), formId);
            Log("Muayene formu kaldırıldı", found[0].Name, Format(found[0].Date));
        });
    }

    // ---- Vesikalık ----

    /// <summary>Program fotoğrafı küçültüp sıkıştırarak gönderir (yaklaşık 50 KB); bu sınır yanlış dosyaya karşı.</summary>
    public const int MaxPhotoBytes = 400 * 1024;

    /// <summary>Çalışanın vesikalığı (JPEG ya da PNG); yoksa boş. Formun başındaki fotoğraf yerine basılır.</summary>
    public byte[]? GetPhoto(long employeeId)
    {
        RequireWrite();
        return _db.Query("SELECT image FROM employee_photo WHERE employee_id = ?", r => Convert.FromBase64String(r.Text(0)), employeeId).FirstOrDefault();
    }

    /// <summary>Vesikalığı koyar, değiştirir; boşsa kaldırır. İşlem kaydına yalnız ne yapıldığı yazılır.</summary>
    public void SetPhoto(long employeeId, byte[]? image)
    {
        RequireWrite();
        var name = _db.Query("SELECT first_name || ' ' || last_name FROM employee WHERE id = ?", r => r.Text(0), employeeId).FirstOrDefault()
            ?? throw new UserException("Çalışan bulunamadı.");
        if (image is { Length: 0 }) image = null;
        if (image is not null)
        {
            if (image.Length > MaxPhotoBytes) throw new UserException("Fotoğraf çok büyük.");
            if (!IsPhoto(image)) throw new UserException("Fotoğraf JPEG ya da PNG olmalı.");
        }
        var had = _db.Number("SELECT COUNT(*) FROM employee_photo WHERE employee_id = ?", employeeId) > 0;
        if (image is null && !had) return;
        _db.InTransaction(() =>
        {
            if (image is null) _db.Execute("DELETE FROM employee_photo WHERE employee_id = ?", employeeId);
            else _db.Execute(
                """
                INSERT INTO employee_photo (employee_id, image, updated_by, updated_at) VALUES (?, ?, ?, ?)
                ON CONFLICT (employee_id) DO UPDATE SET image = excluded.image, updated_by = excluded.updated_by, updated_at = excluded.updated_at
                """,
                employeeId, Convert.ToBase64String(image), CurrentUser!.Username, _now());
            Log(image is null ? "Fotoğraf kaldırıldı" : had ? "Fotoğraf değiştirildi" : "Fotoğraf eklendi", name);
        });
    }

    public static bool IsPhoto(byte[] image) => image is [0xFF, 0xD8, 0xFF, ..] or [0x89, 0x50, 0x4E, 0x47, ..];

    private static void AddCard(Dictionary<string, string> values, Employee e)
    {
        values[Ek2.Name] = e.FullName;
        values[Ek2.NationalId] = e.NationalId;
        values[Ek2.Gender] = Labels.Of(e.Gender);
        values[Ek2.Department] = e.DepartmentName;
    }

    private static Dictionary<string, string> ReadValues(string json) => JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
}
