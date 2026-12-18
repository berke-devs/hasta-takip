using System.Globalization;
using HastaTakip.Core.Data;

namespace HastaTakip.Core;

/// <summary>
/// Programın bütün okuma ve yazma işleri. Yetki burada denetlenir (ekranın düğmeyi gizlemesine güvenilmez) ve her yazma işlem kaydı bırakır.
/// </summary>
public sealed partial class HealthService : IHealthService
{
    /// <summary>Program kayıtlı şifreyi yalnız bu yanıtta siler.</summary>
    public const string WrongLogin = "Kullanıcı adı ya da şifre yanlış.";
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(5);

    private readonly SqliteDatabase _db;
    private readonly Func<DateTime> _now;

    private HealthService(string folder, Func<DateTime> now)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
        _now = now;
        _db = new SqliteDatabase(Path.Combine(folder, FileName));
        try
        {
            Schema.Prepare(_db);
        }
        catch
        {
            _db.Dispose();
            throw;
        }
    }

    public static HealthService Open(string folder, Func<DateTime>? now = null) => new(folder, now ?? (() => DateTime.Now));

    public const string FileName = "hastatakip.db";

    public string Folder { get; }
    public AppUser? CurrentUser { get; private set; }
    /// <summary>Saklanmaz, her seferinde okunur: süreleri sunucuda başka bir oturum değiştirmiş olabilir.</summary>
    public ExamRules Rules => LoadRules();
    public DateOnly Today => DateOnly.FromDateTime(_now());
    public bool CanWrite => CurrentUser?.Role is Role.Admin or Role.Health;
    public bool IsAdmin => CurrentUser?.Role is Role.Admin;

    public StorageInfo GetStorage()
    {
        RequireAdmin();
        return new(Folder, DailyBackupFolder);
    }

    public void Dispose() => _db.Dispose();

    // ---- Oturum ----

    public bool NeedsFirstUser => _db.Number("SELECT COUNT(*) FROM app_user") == 0;

    /// <summary>Programın ilk açılışında yöneticiyi oluşturur ve onunla oturum açar. Yalnız hiç kullanıcı yokken çalışır.</summary>
    public void CreateFirstUser(string username, string fullName, string password)
    {
        if (!NeedsFirstUser) throw new UserException("İlk kullanıcı zaten oluşturulmuş.");
        (username, fullName) = CheckUser(username, fullName);
        CheckPassword(password);
        _db.InTransaction(() =>
        {
            if (NeedsFirstUser is false) throw new UserException("İlk kullanıcı zaten oluşturulmuş.");
            var hash = PasswordHash.Create(password);
            var id = _db.Insert("INSERT INTO app_user (username, full_name, role, password_hash) VALUES (?, ?, ?, ?)",
                username, fullName, Role.Admin, hash);
            CurrentUser = new AppUser(id, username, fullName, Role.Admin, true);
            _loginHash = hash;
            Log("İlk kullanıcı oluşturuldu", fullName);
        });
    }

    /// <summary>Girişteki şifre özeti: şifre başka yerden değişirse (yönetici yeniledi, başka bilgisayarda değişti) bu oturum kapanır.</summary>
    private string? _loginHash;

    /// <summary>Olmayan kullanıcı adında da şifre hesaplanır: yanıtın süresinden adın var olduğu anlaşılmasın.</summary>
    private static readonly Lazy<string> NoUserHash = new(() => PasswordHash.Create(Guid.NewGuid().ToString()));

    public void Login(string username, string password)
    {
        var found = _db.Query("SELECT id, username, full_name, role, active, password_hash, failed_count, locked_until FROM app_user WHERE username = ?",
            r => (User: new AppUser(r.Long(0), r.Text(1), r.Text(2), (Role)r.Int(3), r.Bool(4)), Hash: r.Text(5), Failed: r.Int(6), Locked: r.TimeOrNull(7)),
            NormalizeUsername(username ?? "")).FirstOrDefault();
        password ??= "";

        if (found.User is null)
        {
            PasswordHash.Verify(password, NoUserHash.Value);
            throw new UserException(WrongLogin);
        }
        if (found.Locked > _now())
            throw new UserException($"Çok sayıda yanlış deneme yapıldı. Saat {found.Locked:HH:mm} olunca yeniden deneyin.");

        if (!PasswordHash.Verify(password, found.Hash))
        {
            var failed = found.Failed + 1;
            DateTime? locked = failed >= MaxFailures ? _now() + LockTime : null;
            _db.Execute("UPDATE app_user SET failed_count = ?, locked_until = ? WHERE id = ?", locked is null ? failed : 0, locked, found.User.Id);
            LogAs(found.User.Username, "Hatalı giriş", found.User.FullName);
            throw new UserException(WrongLogin);
        }

        if (!found.User.Active) throw new UserException("Bu kullanıcı kapatılmış. Yöneticinize başvurun.");
        _db.Execute("UPDATE app_user SET failed_count = 0, locked_until = NULL WHERE id = ?", found.User.Id);
        CurrentUser = found.User;
        _loginHash = found.Hash;
        Log("Giriş", found.User.FullName);
    }

    /// <summary>
    /// Sunucuda her işten önce: yönetici bu kullanıcıyı kapattıysa ya da yetkisini değiştirdiyse hemen geçerli olur. Şifresi bu oturum
    /// dışında değiştiyse oturum kapanır.
    /// </summary>
    public bool RefreshCurrentUser()
    {
        CurrentUser = CurrentUser is { } user
            ? _db.Query("SELECT id, username, full_name, role, active, password_hash FROM app_user WHERE id = ? AND active = 1",
                r => (User: new AppUser(r.Long(0), r.Text(1), r.Text(2), (Role)r.Int(3), r.Bool(4)), Hash: r.Text(5)), user.Id)
                .Where(x => _loginHash is null || x.Hash == _loginHash).Select(x => x.User).FirstOrDefault()
            : null;
        return CurrentUser is not null;
    }

    public void Logout()
    {
        if (CurrentUser is { } user) Log("Çıkış", user.FullName);
        CurrentUser = null;
    }

    // ---- Çalışanlar ----

    private const string EmployeeSql =
        """
        SELECT e.id, e.first_name, e.last_name, e.national_id, e.gender, e.collar, e.department_id, d.name, d.vision_care,
               e.hire_date, e.note, e.disabled, e.new_hire, e.works_at_height, e.active,
               (SELECT days FROM employee_period p WHERE p.employee_id = e.id AND p.type = 1), (SELECT days FROM employee_period p WHERE p.employee_id = e.id AND p.type = 2),
               (SELECT days FROM employee_period p WHERE p.employee_id = e.id AND p.type = 3), (SELECT days FROM employee_period p WHERE p.employee_id = e.id AND p.type = 4),
               (SELECT days FROM employee_period p WHERE p.employee_id = e.id AND p.type = 5)
        FROM employee e JOIN department d ON d.id = e.department_id
        """;

    private static Employee ReadEmployee(SqliteDatabase.SqliteRow r) => new()
    {
        Id = r.Long(0), FirstName = r.Text(1), LastName = r.Text(2), NationalId = r.Text(3), Gender = (Gender)r.Int(4), Collar = (Collar)r.Int(5),
        DepartmentId = r.Long(6), DepartmentName = r.Text(7), VisionCare = r.Bool(8), HireDate = r.DateOrNull(9), Note = r.Text(10),
        Disabled = r.Bool(11), NewHire = r.Bool(12), WorksAtHeight = r.Bool(13), Active = r.Bool(14),
        GeneralDays = Days(r, 15), ChestXrayDays = Days(r, 16), VisionDays = Days(r, 17), HearingDays = Days(r, 18), WorkAtHeightDays = Days(r, 19),
    };

    private static int? Days(SqliteDatabase.SqliteRow r, int i) => r.IsNull(i) ? null : r.Int(i);

    public IReadOnlyList<EmployeeStatus> GetEmployees(bool includeLeft = false)
    {
        RequireUser();
        return [.. ReadEmployees(includeLeft).Select(x => x with { Employee = ForViewer(x.Employee) })];
    }

    private List<EmployeeStatus> ReadEmployees(bool includeLeft)
    {
        var last = _db.Query("SELECT employee_id, type, MAX(exam_date), next_date FROM exam WHERE removed_at IS NULL GROUP BY employee_id, type",
                r => (Id: r.Long(0), Type: (ExamType)r.Int(1), Date: r.Date(2), Next: r.DateOrNull(3)))
            .ToDictionary(x => (x.Id, x.Type));
        var requests = _db.Query(
                "SELECT q.employee_id, q.type, q.requested_on, COALESCE(u.full_name, q.created_by) FROM exam_request q LEFT JOIN app_user u ON u.username = q.created_by",
                r => (Id: r.Long(0), Type: (ExamType)r.Int(1), On: r.DateOrNull(2), By: r.Text(3)))
            .ToDictionary(x => (x.Id, x.Type));
        var rules = Rules;
        ExamStatus Status(Employee e, ExamType type)
        {
            var status = rules.Evaluate(e, type, last.TryGetValue((e.Id, type), out var x) ? x.Date : null, Today, x.Next);
            return requests.TryGetValue((e.Id, type), out var q) ? status with { State = ExamState.Requested, RequestedOn = q.On, RequestedBy = q.By } : status;
        }

        return [.. _db.Query(EmployeeSql + (includeLeft ? "" : " WHERE e.active = 1"), ReadEmployee)
            .Select(e => new EmployeeStatus(e, [.. Labels.ExamTypes.Select(type => Status(e, type))]))
            .OrderBy(x => x.Employee.FirstName, TurkishText.Comparer).ThenBy(x => x.Employee.LastName, TurkishText.Comparer)];
    }

    public EmployeeStatus GetEmployee(long id) =>
        GetEmployees(includeLeft: true).FirstOrDefault(x => x.Employee.Id == id) ?? throw new UserException("Çalışan bulunamadı.");

    /// <summary>İzleyici sağlık ve kimlik ayrıntısını hiç almaz; hesap bundan önce yapıldığı için tarihler yine doğrudur.</summary>
    private Employee ForViewer(Employee e) => CanWrite ? e
        : e with { NationalId = "", Note = "", Disabled = false, GeneralDays = null, ChestXrayDays = null, VisionDays = null, HearingDays = null, WorkAtHeightDays = null };

    /// <summary>Yeni çalışanı (Id 0) ekler ya da var olanı günceller. <paramref name="firstExams"/>: yeni çalışanın bilinen son kontrolleri.</summary>
    public long SaveEmployee(Employee input, IReadOnlyDictionary<ExamType, DateOnly>? firstExams = null, Employee? opened = null)
    {
        RequireWrite();
        var e = input with
        {
            FirstName = input.FirstName.Trim(), LastName = input.LastName.Trim(), NationalId = input.NationalId.Trim().ToUpperInvariant(), Note = input.Note.Trim(),
        };
        if (e.FirstName.Length == 0) throw new UserException("Adı yazın.");
        if (e.LastName.Length == 0) throw new UserException("Soyadı yazın.");

        var old = e.Id == 0 ? null : _db.Query(EmployeeSql + " WHERE e.id = ?", ReadEmployee, e.Id).FirstOrDefault()
            ?? throw new UserException("Çalışan bulunamadı.");
        if (old is not null && opened is not null && old != opened)
            throw new UserException("Siz kart açıkken başka biri bu çalışanı değiştirdi. Kartı kapatıp yeniden açın, sonra değişikliğinizi yapın.");
        // Kimlik no: TC ya da (yurt dışından gelen çalışanda) pasaport, yabancı kimlik no; biçimi denetlenmez, boş olabilir.
        if (e.NationalId.Length > 20) throw new UserException("Kimlik no en çok 20 karakter olabilir.");
        if (old?.NationalId != e.NationalId && e.NationalId.Length > 0)
        {
            var owner = _db.Query(EmployeeSql + " WHERE e.national_id = ? AND e.id <> ?", ReadEmployee, e.NationalId, e.Id).FirstOrDefault();
            if (owner is not null)
                throw new UserException($"Bu kimlik no zaten kayıtlı: {owner.FullName}{(owner.Active ? "" : " (işten ayrıldı)")}.");
        }

        if (!Enum.IsDefined(e.Gender)) throw new UserException("Cinsiyeti seçin.");
        if (!Enum.IsDefined(e.Collar)) throw new UserException("Yaka tipini seçin.");
        var department = GetDepartments().FirstOrDefault(d => d.Id == e.DepartmentId) ?? throw new UserException("Bölümü seçin.");
        if (department.Collar != e.Collar) throw new UserException($"{department.Name} bölümü {Lower(Labels.Of(department.Collar))} için tanımlı.");
        e = e with { DepartmentName = department.Name };
        foreach (var (type, date) in firstExams ?? new Dictionary<ExamType, DateOnly>()) CheckExam(type, date);
        foreach (var type in Labels.ExamTypes)
            if (e.DaysFor(type) is { } days && days is < 1 or > 3650) throw new UserException($"{Labels.Of(type)} aralığı 1 ile 3650 gün arasında olmalı.");

        var id = e.Id;
        _db.InTransaction(() =>
        {
            if (old is null)
            {
                id = InsertEmployee(e);
                SavePeriods(id, e);
                Log("Çalışan eklendi", e.FullName, $"{e.DepartmentName}, {Lower(Labels.Of(e.Collar))}");
                foreach (var (type, date) in firstExams ?? new Dictionary<ExamType, DateOnly>()) InsertExam(id, e.FullName, type, date, "");
                return;
            }

            var changes = Changes(old, e);
            if (changes.Count == 0) return;
            _db.Execute(
                """
                UPDATE employee SET first_name = ?, last_name = ?, national_id = ?, gender = ?, collar = ?, department_id = ?, hire_date = ?, note = ?,
                                    disabled = ?, new_hire = ?, works_at_height = ?
                WHERE id = ?
                """,
                e.FirstName, e.LastName, e.NationalId, e.Gender, e.Collar, e.DepartmentId, e.HireDate, e.Note, e.Disabled, e.NewHire, e.WorksAtHeight, e.Id);
            SavePeriods(e.Id, e);
            // Engelli, yeni giren, cinsiyet ya da yaka değişip süre değiştiyse eski sonraki tarih geçerli kalmasın.
            var rules = Rules;
            foreach (var type in Labels.ExamTypes.Where(t => rules.PeriodDays(old, t) != rules.PeriodDays(e, t)))
                if (_db.Execute("UPDATE exam SET next_date = NULL WHERE employee_id = ? AND type = ? AND next_date IS NOT NULL", e.Id, type) > 0)
                    changes.Add($"{Labels.Of(type)} sonraki tarihi süreye göre yeniden hesaplandı");
            Log("Çalışan değiştirildi", e.FullName, string.Join("; ", changes));
        });
        return id;
    }

    /// <summary>Kişiye özel kontrol aralıkları: yalnız kuraldan ayrı olanlar saklanır.</summary>
    private void SavePeriods(long id, Employee e)
    {
        _db.Execute("DELETE FROM employee_period WHERE employee_id = ?", id);
        foreach (var type in Labels.ExamTypes)
            if (e.DaysFor(type) is { } days) _db.Execute("INSERT INTO employee_period (employee_id, type, days) VALUES (?, ?, ?)", id, type, days);
    }

    private long InsertEmployee(Employee e) => _db.Insert(
        """
        INSERT INTO employee (first_name, last_name, national_id, gender, collar, department_id, hire_date, note, disabled, new_hire, works_at_height)
        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
        """,
        e.FirstName, e.LastName, e.NationalId, e.Gender, e.Collar, e.DepartmentId, e.HireDate, e.Note, e.Disabled, e.NewHire, e.WorksAtHeight);

    private static List<string> Changes(Employee old, Employee e)
    {
        var list = new List<string>();
        void Add(string name, string before, string after)
        {
            if (before != after) list.Add($"{name}: {(before.Length == 0 ? "boş" : before)} → {(after.Length == 0 ? "boş" : after)}");
        }
        static string YesNo(bool value) => value ? "evet" : "hayır";

        Add("Ad", old.FullName, e.FullName);
        if (old.NationalId != e.NationalId) list.Add($"Kimlik no: {NationalId.Mask(old.NationalId)} → {NationalId.Mask(e.NationalId)}");
        Add("Cinsiyet", Labels.Of(old.Gender), Labels.Of(e.Gender));
        Add("Yaka", Labels.Of(old.Collar), Labels.Of(e.Collar));
        Add("Bölüm", old.DepartmentName, e.DepartmentName);
        Add("İşe giriş", Format(old.HireDate), Format(e.HireDate));
        Add("Yeni giren", YesNo(old.NewHire), YesNo(e.NewHire));
        Add("Yüksekte çalışır", YesNo(old.WorksAtHeight), YesNo(e.WorksAtHeight));
        // Sağlık bilgisi: değiştiği yazılır, içeriği yazılmaz.
        if (old.Disabled != e.Disabled) list.Add("Engel durumu değişti");
        if (old.Note != e.Note) list.Add("Açıklama değişti");
        foreach (var type in Labels.ExamTypes.Where(t => old.DaysFor(t) != e.DaysFor(t))) list.Add($"{Labels.Of(type)} kontrol aralığı değişti");
        return list;
    }

    /// <summary>Çalışan silinmez: ayrılınca listeden çıkar, geçmişi durur, gerekirse geri alınır.</summary>
    public void SetEmployeeActive(long id, bool active)
    {
        RequireWrite();
        var e = GetEmployee(id).Employee;
        if (e.Active == active) return;
        _db.InTransaction(() =>
        {
            _db.Execute("UPDATE employee SET active = ? WHERE id = ?", active, id);
            Log(active ? "İşe döndü" : "İşten ayrıldı", e.FullName);
        });
    }

    // ---- Kontroller ----

    public IReadOnlyList<ExamRecord> GetExams(long employeeId)
    {
        RequireUser();
        return _db.Query(
            """
            SELECT x.id, x.employee_id, x.type, x.exam_date, x.note, COALESCE(u.full_name, x.created_by), x.created_at, x.next_date, x.reason
            FROM exam x LEFT JOIN app_user u ON u.username = x.created_by
            WHERE x.employee_id = ? AND x.removed_at IS NULL ORDER BY x.exam_date DESC, x.type
            """,
            r => new ExamRecord(r.Long(0), r.Long(1), (ExamType)r.Int(2), r.Date(3), CanWrite ? r.Text(4) : "", r.Text(5), r.Time(6), r.DateOrNull(7), r.Text(8)), employeeId);
    }

    /// <summary>Seçilen çalışanlara aynı günün kontrollerini ekler; o gün zaten kayıtlı olanı atlar. Eklenen kayıt sayısını döner.</summary>
    /// <param name="reason">Boş ya da "Periyodik": periyodik; yoksa yer değişikliği, işe dönüş, diğer.</param>
    public int AddExams(IEnumerable<long> employeeIds, IEnumerable<ExamType> types, DateOnly date, string note, DateOnly? next = null, string reason = "")
    {
        RequireWrite();
        reason = (reason ?? "").Trim();
        if (reason == Labels.Periodic) reason = "";
        if (reason.Length > 0 && !Labels.ExamReasons.Contains(reason)) throw new UserException("Kontrolün nedenini listeden seçin.");
        var chosen = types.Distinct().ToList();
        if (chosen.Count == 0) throw new UserException("En az bir kontrol seçin.");
        foreach (var type in chosen) CheckExam(type, date);
        if (next <= date) throw new UserException("Sonraki tarih, yapıldığı tarihten sonra olmalı.");
        if (next > date.AddYears(10)) throw new UserException("Sonraki tarihi denetleyin.");
        var names = GetEmployees(includeLeft: true).ToDictionary(x => x.Employee.Id, x => x.Employee.FullName);
        var added = 0;
        _db.InTransaction(() =>
        {
            foreach (var id in employeeIds.Distinct())
            {
                if (!names.TryGetValue(id, out var name)) throw new UserException("Çalışan bulunamadı.");
                foreach (var type in chosen)
                    if (InsertExam(id, name, type, date, note.Trim(), next, reason)) added++;
            }
        });
        return added;
    }

    private bool InsertExam(long employeeId, string name, ExamType type, DateOnly date, string note, DateOnly? next = null, string reason = "")
    {
        if (_db.Number("SELECT COUNT(*) FROM exam WHERE employee_id = ? AND type = ? AND exam_date = ? AND removed_at IS NULL", employeeId, type, date) > 0)
            return false;
        _db.Execute("INSERT INTO exam (employee_id, type, exam_date, next_date, note, reason, created_by, created_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
            employeeId, type, date, next, note, reason, CurrentUser!.Username, _now());
        // İstenen kontrolün sonucu geldi. İstekten önceki bir tarih eski bir kontroldür, isteği kapatmaz.
        _db.Execute("DELETE FROM exam_request WHERE employee_id = ? AND type = ? AND (requested_on IS NULL OR requested_on <= ?)", employeeId, type, date);
        Log("Kontrol eklendi", name, $"{Labels.Of(type)}: {Format(date)}{(reason.Length > 0 ? $" ({reason.ToLower(TurkishText.Culture)})" : "")}{(next is null ? "" : $", sonraki {Format(next)}")}");
        return true;
    }

    /// <summary>Yanlış girilen kontrolü geçmişten çıkarır; kayıt veritabanında "kaldırıldı" olarak kalır.</summary>
    public void RemoveExam(long examId)
    {
        RequireWrite();
        var found = _db.Query(
            "SELECT x.type, x.exam_date, e.first_name || ' ' || e.last_name FROM exam x JOIN employee e ON e.id = x.employee_id WHERE x.id = ? AND x.removed_at IS NULL",
            r => (Type: (ExamType)r.Int(0), Date: r.Date(1), Name: r.Text(2)), examId);
        if (found.Count == 0) throw new UserException("Kontrol kaydı bulunamadı.");
        _db.InTransaction(() =>
        {
            _db.Execute("UPDATE exam SET removed_by = ?, removed_at = ? WHERE id = ?", CurrentUser!.Username, _now(), examId);
            Log("Kontrol kaldırıldı", found[0].Name, $"{Labels.Of(found[0].Type)}: {Format(found[0].Date)}");
        });
    }

    /// <summary>Dışarıda yapılacak kontrolü "istendi" yapar; zaten istenmişse tarihini düzeltir. Değişen kişi sayısını döner.</summary>
    /// <param name="date">İstendiği gün; bilinmiyorsa boş.</param>
    public int RequestExams(IEnumerable<long> employeeIds, ExamType type, DateOnly? date)
    {
        RequireWrite();
        if (type != Labels.Outside) throw new UserException($"Yalnız {Lower(Labels.Of(Labels.Outside))} istendi olarak işaretlenir.");
        if (date > Today) throw new UserException("İstendiği tarih bugünden ileri olamaz.");
        if (date?.Year < 1970) throw new UserException("İstendiği tarihi denetleyin.");
        var people = GetEmployees(includeLeft: true).ToDictionary(x => x.Employee.Id);
        var changed = 0;
        _db.InTransaction(() =>
        {
            foreach (var id in employeeIds.Distinct())
            {
                if (!people.TryGetValue(id, out var person)) throw new UserException("Çalışan bulunamadı.");
                var status = person[type];
                if (status.Last >= date) throw new UserException($"{person.Employee.FullName}: {Lower(Labels.Of(type))} {Format(status.Last)} tarihinde yapılmış. İstendiği tarih bundan sonra olmalı.");
                if (status.State == ExamState.Requested && status.RequestedOn == date) continue;
                InsertRequest(id, type, date);
                Log("Kontrol istendi", person.Employee.FullName, Labels.Of(type) + (date is null ? "" : $": {Format(date)}"));
                changed++;
            }
        });
        return changed;
    }

    private void InsertRequest(long employeeId, ExamType type, DateOnly? date) =>
        _db.Execute("INSERT OR REPLACE INTO exam_request (employee_id, type, requested_on, created_by, created_at) VALUES (?, ?, ?, ?, ?)",
            employeeId, type, date, CurrentUser!.Username, _now());

    public void CancelRequest(long employeeId, ExamType type)
    {
        RequireWrite();
        var name = GetEmployee(employeeId).Employee.FullName;
        _db.InTransaction(() =>
        {
            if (_db.Execute("DELETE FROM exam_request WHERE employee_id = ? AND type = ?", employeeId, type) > 0) Log("Kontrol isteği kaldırıldı", name, Labels.Of(type));
        });
    }

    private void CheckExam(ExamType type, DateOnly date)
    {
        if (!Enum.IsDefined(type)) throw new UserException("Kontrolü seçin.");
        if (date > Today) throw new UserException("Kontrol tarihi bugünden ileri olamaz.");
        if (date.Year < 1970) throw new UserException("Kontrol tarihini denetleyin.");
    }

    // ---- Bölümler ve süreler ----

    public IReadOnlyList<Department> GetDepartments()
    {
        RequireUser();
        return [.. _db.Query("SELECT id, name, collar, vision_care, active FROM department",
                r => new Department(r.Long(0), r.Text(1), (Collar)r.Int(2), r.Bool(3), r.Bool(4)))
            .OrderBy(d => d.Collar).ThenBy(d => d.Name, TurkishText.Comparer)];
    }

    public void SaveDepartment(Department input)
    {
        RequireAdmin();
        var d = input with { Name = input.Name.Trim() };
        if (d.Name.Length == 0) throw new UserException("Bölüm adını yazın.");
        var all = GetDepartments();
        if (all.Any(x => x.Id != d.Id && x.Collar == d.Collar && TurkishText.Comparer.Equals(x.Name, d.Name)))
            throw new UserException("Bu yaka tipinde aynı adlı bir bölüm var.");
        var old = all.FirstOrDefault(x => x.Id == d.Id);
        if (old is not null)
        {
            // Ayrılanlar da sayılır: işe dönerse bölümü yerinde olmalı.
            var people = _db.Number("SELECT COUNT(*) FROM employee WHERE department_id = ?", d.Id);
            if (people > 0 && old.Collar != d.Collar) throw new UserException($"Bölümde {people} çalışan var; yaka tipi değiştirilemez.");
            var working = _db.Number("SELECT COUNT(*) FROM employee WHERE department_id = ? AND active = 1", d.Id);
            if (working > 0 && !d.Active) throw new UserException($"Bölümde {working} çalışan var; önce onları başka bölüme alın.");
        }
        _db.InTransaction(() =>
        {
            if (old is null)
                _db.Execute("INSERT INTO department (name, collar, vision_care, active) VALUES (?, ?, ?, ?)", d.Name, d.Collar, d.VisionCare, d.Active);
            else
                _db.Execute("UPDATE department SET name = ?, collar = ?, vision_care = ?, active = ? WHERE id = ?", d.Name, d.Collar, d.VisionCare, d.Active, d.Id);
            Log(old is null ? "Bölüm eklendi" : "Bölüm değiştirildi", d.Name,
                $"{Labels.Of(d.Collar)}{(d.VisionCare ? ", görmede dikkat" : "")}{(d.Active ? "" : ", kapalı")}");
        });
    }

    private static readonly (string Key, string Label, Func<ExamRules, int> Get, Func<ExamRules, int, ExamRules> Set)[] RuleFields =
    [
        ("general_disabled", "Muayene, engelli", r => r.GeneralDisabled, (r, v) => r with { GeneralDisabled = v }),
        ("general_new_hire", "Muayene, yeni giren", r => r.GeneralNewHire, (r, v) => r with { GeneralNewHire = v }),
        ("general_female_blue", "Muayene, kadın, mavi yaka", r => r.GeneralFemaleBlue, (r, v) => r with { GeneralFemaleBlue = v }),
        ("general_female", "Muayene, kadın, beyaz yaka", r => r.GeneralFemale, (r, v) => r with { GeneralFemale = v }),
        ("general_male", "Muayene, erkek", r => r.GeneralMale, (r, v) => r with { GeneralMale = v }),
        ("chest_xray", "Akciğer grafisi", r => r.ChestXray, (r, v) => r with { ChestXray = v }),
        ("vision_blue", "Görme, mavi yaka", r => r.VisionBlue, (r, v) => r with { VisionBlue = v }),
        ("vision_white", "Görme, beyaz yaka", r => r.VisionWhite, (r, v) => r with { VisionWhite = v }),
        ("hearing_blue", "İşitme, mavi yaka", r => r.HearingBlue, (r, v) => r with { HearingBlue = v }),
        ("hearing_white", "İşitme, beyaz yaka", r => r.HearingWhite, (r, v) => r with { HearingWhite = v }),
        ("work_at_height", "Yüksekte çalışma", r => r.WorkAtHeight, (r, v) => r with { WorkAtHeight = v }),
        ("warning_days", "Uyarı süresi", r => r.WarningDays, (r, v) => r with { WarningDays = v }),
    ];

    private ExamRules LoadRules()
    {
        var saved = _db.Query("SELECT key, days FROM rule", r => (Key: r.Text(0), Days: r.Int(1))).ToDictionary(x => x.Key, x => x.Days);
        return RuleFields.Aggregate(new ExamRules(), (rules, f) => saved.TryGetValue(f.Key, out var days) ? f.Set(rules, days) : rules);
    }

    public void SaveRules(ExamRules rules)
    {
        RequireAdmin();
        foreach (var f in RuleFields)
        {
            var least = f.Key is "work_at_height" or "warning_days" ? 0 : 1;
            if (f.Get(rules) < least || f.Get(rules) > 3650) throw new UserException($"{f.Label}: {least} ile 3650 arasında bir gün sayısı yazın.");
        }
        var old = Rules;
        var changes = RuleFields.Where(f => f.Get(rules) != f.Get(old)).Select(f => $"{f.Label}: {f.Get(old)} → {f.Get(rules)} gün").ToList();
        if (changes.Count == 0) return;
        _db.InTransaction(() =>
        {
            foreach (var f in RuleFields)
                _db.Execute("INSERT INTO rule (key, days) VALUES (?, ?) ON CONFLICT (key) DO UPDATE SET days = excluded.days", f.Key, f.Get(rules));
            Log("Süreler değiştirildi", "", string.Join("; ", changes));
        });
    }

    // ---- Kullanıcılar ----

    public IReadOnlyList<AppUser> GetUsers()
    {
        RequireAdmin();
        return [.. _db.Query(
                """
                SELECT u.id, u.username, u.full_name, u.role, u.active, (SELECT MAX(a.at) FROM audit a WHERE a.username = u.username AND a.action = 'Giriş')
                FROM app_user u
                """,
                r => new AppUser(r.Long(0), r.Text(1), r.Text(2), (Role)r.Int(3), r.Bool(4), r.TimeOrNull(5)))
            .OrderByDescending(u => u.Active).ThenBy(u => u.FullName, TurkishText.Comparer)];
    }

    /// <summary>Şifre yalnız yeni kullanıcıda zorunlu; var olan kullanıcıda boş bırakılırsa değişmez.</summary>
    public void SaveUser(AppUser input, string password)
    {
        RequireAdmin();
        var (username, fullName) = CheckUser(input.Username, input.FullName);
        if (!Enum.IsDefined(input.Role)) throw new UserException("Yetkiyi seçin.");
        var users = GetUsers();
        var old = users.FirstOrDefault(u => u.Id == input.Id);
        if (users.Any(u => u.Id != input.Id && u.Username == username)) throw new UserException("Bu kullanıcı adı alınmış.");
        // İşlem ve kontrol kayıtları kullanıcı adını taşır; ad değişirse geçmişin sahibi belirsizleşir.
        if (old is not null && old.Username != username) throw new UserException("Kullanıcı adı sonradan değiştirilemez.");
        if (old is null || password.Length > 0) CheckPassword(password);
        if (old is not null && !users.Any(u => u.Id != input.Id && u is { Active: true, Role: Role.Admin }) && input is not { Active: true, Role: Role.Admin })
            throw new UserException("En az bir açık yönetici kalmalı.");

        _db.InTransaction(() =>
        {
            if (old is null)
                _db.Execute("INSERT INTO app_user (username, full_name, role, password_hash, active) VALUES (?, ?, ?, ?, ?)",
                    username, fullName, input.Role, PasswordHash.Create(password), input.Active);
            else
            {
                _db.Execute("UPDATE app_user SET full_name = ?, role = ?, active = ? WHERE id = ?", fullName, input.Role, input.Active, input.Id);
                if (password.Length > 0 && SetPassword(input.Id, password) is var hash && input.Id == CurrentUser!.Id) _loginHash = hash;
            }
            Log(old is null ? "Kullanıcı eklendi" : "Kullanıcı değiştirildi", fullName,
                $"{Labels.Of(input.Role)}{(input.Active ? "" : ", kapalı")}{(old is not null && password.Length > 0 ? ", şifre yenilendi" : "")}");
        });
        if (input.Id == CurrentUser!.Id) CurrentUser = input with { Username = username, FullName = fullName };
    }

    public void ChangeMyPassword(string current, string next)
    {
        var user = RequireUser();
        var hash = _db.Query("SELECT password_hash FROM app_user WHERE id = ?", r => r.Text(0), user.Id)[0];
        if (!PasswordHash.Verify(current, hash)) throw new UserException("Şu anki şifre yanlış.");
        CheckPassword(next);
        _db.InTransaction(() =>
        {
            _loginHash = SetPassword(user.Id, next);
            Log("Şifre değiştirildi", user.FullName);
        });
    }

    /// <summary>Kullanıcının başka bilgisayarlardaki oturumları kapanır (<see cref="RefreshCurrentUser"/>).</summary>
    private string SetPassword(long userId, string password)
    {
        var hash = PasswordHash.Create(password);
        _db.Execute("UPDATE app_user SET password_hash = ?, failed_count = 0, locked_until = NULL WHERE id = ?", hash, userId);
        return hash;
    }

    private static (string Username, string FullName) CheckUser(string username, string fullName)
    {
        username = NormalizeUsername(username);
        if (username.Length < 3 || username.Contains(' ')) throw new UserException("Kullanıcı adı en az 3 harf olmalı, boşluk içermemeli.");
        if (fullName.Trim().Length == 0) throw new UserException("Ad soyadı yazın.");
        return (username, fullName.Trim());
    }

    private static void CheckPassword(string password)
    {
        if (password.Length < PasswordHash.MinLength) throw new UserException($"Şifre en az {PasswordHash.MinLength} karakter olmalı.");
    }

    /// <summary>Büyük/küçük harf ve ı/i farkı girişte sorun olmasın.</summary>
    private static string NormalizeUsername(string username) => TurkishText.Fold(username.Trim());

    // ---- İşlem kayıtları ve yedek ----

    public IReadOnlyList<AuditEntry> GetAudit(int limit = 2000)
    {
        RequireAdmin();
        return _db.Query(
            """
            SELECT a.id, a.at, COALESCE(u.full_name, a.username), a.action, a.subject, a.detail
            FROM audit a LEFT JOIN app_user u ON u.username = a.username ORDER BY a.id DESC LIMIT ?
            """,
            r => new AuditEntry(r.Long(0), r.Time(1), r.Text(2), r.Text(3), r.Text(4), r.Text(5)), limit);
    }

    private void Log(string action, string subject, string detail = "") => LogAs(CurrentUser!.Username, action, subject, detail);

    private void LogAs(string username, string action, string subject, string detail = "") =>
        _db.Execute("INSERT INTO audit (at, username, action, subject, detail) VALUES (?, ?, ?, ?, ?)", _now(), username, action, subject, detail);

    /// <summary>Seçilen klasöre tam yedek yazar ve dosyanın yolunu döner.</summary>
    public string Backup(string targetFolder)
    {
        RequireAdmin();
        var path = Path.Combine(targetFolder, $"hastatakip-{_now():yyyy-MM-dd-HHmmss}.db");
        _db.Execute("VACUUM INTO ?", path);
        Log("Yedek alındı", "", path);
        return path;
    }

    /// <summary>Yedeği bayt olarak verir: sunucudan isteyen yöneticinin bilgisayarına gider, sunucuda kopyası kalmaz.</summary>
    public byte[] GetBackup()
    {
        RequireAdmin();
        var path = Path.Combine(Folder, $"gecici-{Guid.NewGuid():N}.db");
        try
        {
            _db.Execute("VACUUM INTO ?", path);
            Log("Yedek alındı", "", "yöneticinin bilgisayarına");
            return File.ReadAllBytes(path);
        }
        finally { File.Delete(path); }
    }

    private static readonly string SessionActions = "'Giriş', 'Çıkış', 'Hatalı giriş'";

    public long GetChangeStamp()
    {
        RequireUser();
        return _db.Number($"SELECT COALESCE(MAX(id), 0) FROM audit WHERE action NOT IN ({SessionActions})");
    }

    public string DailyBackupFolder => Path.Combine(Folder, "yedek");

    /// <summary>Günde bir, program açılırken. Son 30 günün yedeği durur.</summary>
    public void DailyBackup()
    {
        Directory.CreateDirectory(DailyBackupFolder);
        var path = Path.Combine(DailyBackupFolder, $"gunluk-{Today:yyyy-MM-dd}.db");
        if (!File.Exists(path))
        {
            // Yarım kalan yedek günün yedeği sanılmasın: önce geçici adla yazılır.
            var part = path + ".yarim";
            File.Delete(part);
            _db.Execute("VACUUM INTO ?", part);
            File.Move(part, path);
        }
        foreach (var old in Directory.GetFiles(DailyBackupFolder, "gunluk-*.db").OrderDescending().Skip(30)) File.Delete(old);
    }

    // ---- Yetki ----

    private AppUser RequireUser() => CurrentUser ?? throw new UserException("Önce giriş yapın.");

    private void RequireWrite()
    {
        RequireUser();
        if (!CanWrite) throw new UserException("Bu işlem için yetkiniz yok.");
    }

    private void RequireAdmin()
    {
        RequireUser();
        if (!IsAdmin) throw new UserException("Bu işlemi yalnız yönetici yapabilir.");
    }

    private static string Format(DateOnly? date) => date?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "";
    private static string Lower(string text) => text.ToLower(TurkishText.Culture);

    // ---- Demo ----

    /// <summary>Uydurma verilerle açar (--demo). Kullanıcısının şifresi rastgeledir; oturum doğrudan açılır. Dolu bir klasörde çalışmaz.</summary>
    public static HealthService OpenDemo(string folder, Func<DateTime>? now = null)
    {
        var service = Open(folder, now);
        try
        {
            if (!service.NeedsFirstUser) throw new InvalidOperationException("Demo yalnız boş bir klasörde açılır.");
            service.CreateFirstUser("demo", "Demo Kullanıcı", Guid.NewGuid().ToString());
            DemoData.Fill(service, service._db);
            return service;
        }
        catch
        {
            service.Dispose();
            throw;
        }
    }
}
