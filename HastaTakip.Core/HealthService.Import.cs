using HastaTakip.Core.Import;

namespace HastaTakip.Core;

public sealed partial class HealthService
{
    /// <summary>
    /// Tablodan okunan çalışanları ekler; ya hepsi yazılır ya hiçbiri. Kayıtlı olana dokunmaz: aynı tablo ikinci kez aktarılırsa kimse
    /// yinelenmez. Yanlış tablo aktarılırsa dönülebilsin diye önce yedek alır.
    /// </summary>
    public ImportResult ImportEmployees(IReadOnlyList<ImportPerson> people)
    {
        RequireAdmin();
        if (people.Count == 0) throw new UserException("Aktarılacak çalışan yok.");
        Directory.CreateDirectory(DailyBackupFolder);
        var backup = Path.Combine(DailyBackupFolder, $"aktarma-oncesi-{_now():yyyy-MM-dd-HHmmss}.db");
        if (!File.Exists(backup)) _db.Execute("VACUUM INTO ?", backup);

        var skipped = new List<string>();
        var (added, exams, opened) = (0, 0, 0);
        _db.InTransaction(() =>
        {
            var rules = Rules;
            var known = ReadEmployees(includeLeft: true).Select(x => x.Employee).ToList();
            var departments = GetDepartments().ToList();
            foreach (var person in people)
            {
                var e = person.Employee;
                void Require(bool ok, string message)
                {
                    if (!ok) throw new UserException($"{person.Row}. satır: {message}");
                }
                Require(e.FirstName.Trim().Length > 0 && e.LastName.Trim().Length > 0 && e.DepartmentName.Trim().Length > 0, "ad, soyad ya da bölüm boş.");
                Require(Enum.IsDefined(e.Gender) && Enum.IsDefined(e.Collar), "cinsiyet ya da yaka boş.");
                Require(e.NationalId.Length <= 20, "kimlik no 20 karakterden uzun.");

                // TC no'su olmayanlar adı ve bölümüyle tanınır.
                var same = known.FirstOrDefault(k => e.NationalId.Length > 0 && k.NationalId == e.NationalId
                    || (e.NationalId.Length == 0 || k.NationalId.Length == 0) && k.Collar == e.Collar
                    && TurkishText.Fold(k.FullName) == TurkishText.Fold(e.FullName) && TurkishText.Fold(k.DepartmentName) == TurkishText.Fold(e.DepartmentName));
                if (same is not null)
                {
                    skipped.Add($"{person.Row}. satır, {e.FullName}: zaten kayıtlı");
                    continue;
                }

                var department = departments.FirstOrDefault(d => d.Collar == e.Collar && TurkishText.Fold(d.Name) == TurkishText.Fold(e.DepartmentName));
                if (department is null)
                {
                    var care = departments.Any(d => d.VisionCare && TurkishText.Fold(e.DepartmentName).Contains(TurkishText.Fold(d.Name), StringComparison.Ordinal));
                    var id = _db.Insert("INSERT INTO department (name, collar, vision_care) VALUES (?, ?, ?)", e.DepartmentName.Trim(), e.Collar, care);
                    departments.Add(department = new Department(id, e.DepartmentName.Trim(), e.Collar, care, true));
                    opened++;
                }

                e = e with { DepartmentId = department.Id, DepartmentName = department.Name, Active = true };
                e = e with { Id = InsertEmployee(e) };
                known.Add(e);
                added++;
                foreach (var exam in person.Exams)
                {
                    Require(Enum.IsDefined(exam.Type) && exam.Date <= Today && exam.Date.Year >= 1970 && (exam.Next is null || exam.Next > exam.Date), "kontrol tarihi hatalı.");
                    var period = rules.PeriodDays(e, exam.Type);
                    var next = period > 0 && exam.Next == exam.Date.AddDays(period) ? null : exam.Next;
                    _db.Execute("INSERT INTO exam (employee_id, type, exam_date, next_date, created_by, created_at) VALUES (?, ?, ?, ?, ?, ?)",
                        e.Id, exam.Type, exam.Date, next, CurrentUser!.Username, _now());
                    exams++;
                }
                foreach (var type in person.Requested ?? [])
                {
                    Require(type == Labels.Outside, "istenen kontrol hatalı.");
                    InsertRequest(e.Id, type, null);
                }
            }
            Log("Excel'den aktarıldı", "", $"{added} çalışan, {exams} kontrol, {opened} yeni bölüm{(skipped.Count > 0 ? $"; {skipped.Count} kişi zaten kayıtlıydı" : "")}");
        });
        return new(added, exams, opened, skipped);
    }
}
