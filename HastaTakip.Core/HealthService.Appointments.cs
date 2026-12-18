using System.Globalization;

namespace HastaTakip.Core;

/// <summary>Randevular. Nedeni sağlık bilgisidir: yalnız yazma yetkisi olan görür.</summary>
public sealed partial class HealthService
{
    /// <summary>Aynı saatte başka randevu varken verilen hatanın sonu; pencere bunu görünce "Yine de kaydet" der.</summary>
    public const string ClashHint = "Yine de aynı saate yazmak için bir kez daha basın.";

    /// <summary>Durum: kişi o gün izinli, raporlu ya da sevkli işaretliyse bekleyen randevusu da öyle görünür (işaret nereden konursa konsun).</summary>
    private string AppointmentSql =>
        $"""
        SELECT a.id, a.employee_id, CASE WHEN e.id IS NULL THEN a.name ELSE e.first_name || ' ' || e.last_name END, COALESCE(d.name, ''), a.day, a.time,
               a.reason, a.phone, a.note,
               CASE WHEN a.state = {(int)AppointmentState.Waiting} AND a.day <= '{Iso(Today)}' AND b.since <= a.day THEN b.state ELSE a.state END, a.created_by, a.version
        FROM appointment a LEFT JOIN employee e ON e.id = a.employee_id LEFT JOIN department d ON d.id = e.department_id LEFT JOIN employee_absence b ON b.employee_id = a.employee_id
        """;

    private List<Appointment> ReadAppointments(string where, params object?[] args) => _db.Query($"{AppointmentSql} WHERE a.removed_at IS NULL AND ({where}) ORDER BY a.day, a.time, a.id",
        r => new Appointment
        {
            Id = r.Long(0), EmployeeId = r.IsNull(1) ? null : r.Long(1), Name = r.Text(2), Department = r.Text(3), Day = r.Date(4),
            Time = TimeOnly.ParseExact(r.Text(5), "HH:mm", CultureInfo.InvariantCulture), Reason = r.Text(6), Phone = r.Text(7), Note = r.Text(8),
            State = (AppointmentState)r.Int(9), CreatedBy = r.Text(10), Version = r.Int(11),
        }, args);

    /// <summary>İki gün arasındaki (ikisi de dahil) randevular, gün ve saat sırasıyla.</summary>
    public IReadOnlyList<Appointment> GetAppointments(DateOnly from, DateOnly to)
    {
        RequireWrite();
        return ReadAppointments("a.day BETWEEN ? AND ?", from, to);
    }

    /// <summary>Yeni randevu verir ya da olanı değiştirir (erteler). Günü ya da saati değişen randevu yeniden bekleyen olur.</summary>
    /// <param name="allowClash">Aynı saatte başka bekleyen randevu olsa da yazılsın.</param>
    public long SaveAppointment(Appointment input, bool allowClash)
    {
        RequireWrite();
        var a = input with { Name = input.Name.Trim(), Reason = input.Reason.Trim(), Phone = input.Phone.Trim(), Note = input.Note.Trim() };
        if (a.EmployeeId is null && a.Name.Length < 3) throw new UserException("Kişinin adını ve soyadını yazın.");
        if (a.Reason.Length == 0) throw new UserException("Randevunun nedenini seçin.");
        if (a.Name.Length > 80 || a.Reason.Length > 60 || a.Phone.Length > 30 || a.Note.Length > 500) throw new UserException("Yazılardan biri çok uzun.");
        var time = a.Time.ToString("HH:mm", CultureInfo.InvariantCulture);
        var id = a.Id;
        _db.InTransaction(() =>
        {
            if (a.EmployeeId is { } employee && _db.Number("SELECT COUNT(*) FROM employee WHERE id = ?", employee) == 0) throw new UserException("Çalışan bulunamadı.");
            var old = id == 0 ? null : ReadAppointments("a.id = ?", id).FirstOrDefault() ?? throw new UserException("Randevu bulunamadı.");
            if (old is not null && old.Version != a.Version) throw new UserException("Bu randevuyu siz açtıktan sonra başka biri değiştirdi. Kapatıp yeniden açın.");
            var moved = old is null || old.Day != a.Day || old.Time.ToString("HH:mm", CultureInfo.InvariantCulture) != time;
            if (moved && a.Day < Today) throw new UserException("Geçmiş bir güne randevu verilemez.");
            if (a.Day > Today.AddYears(2)) throw new UserException("Randevu gününü denetleyin.");
            if (moved && !allowClash && ReadAppointments("a.day = ? AND a.time = ? AND a.id <> ?", a.Day, time, id).FirstOrDefault(x => x.State == AppointmentState.Waiting) is { } other)
                throw new UserException($"{Format(a.Day)} {time} dolu: {other.Name}. {ClashHint}");

            var stored = a.EmployeeId is null ? a.Name : "";
            if (old is null)
                id = _db.Insert(
                    """
                    INSERT INTO appointment (employee_id, name, day, time, reason, phone, note, state, version, created_by, created_at, updated_by, updated_at)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, 1, ?, ?, ?, ?)
                    """,
                    a.EmployeeId, stored, a.Day, time, a.Reason, a.Phone, a.Note, AppointmentState.Waiting, CurrentUser!.Username, _now(), CurrentUser.Username, _now());
            else
                _db.Execute(
                    "UPDATE appointment SET employee_id = ?, name = ?, day = ?, time = ?, reason = ?, phone = ?, note = ?, state = ?, version = version + 1, updated_by = ?, updated_at = ? WHERE id = ?",
                    a.EmployeeId, stored, a.Day, time, a.Reason, a.Phone, a.Note, moved ? AppointmentState.Waiting : old.State, CurrentUser!.Username, _now(), id);
            var saved = ReadAppointments("a.id = ?", id)[0];
            Log(old is null ? "Randevu verildi" : moved ? "Randevu ertelendi" : "Randevu değiştirildi", saved.Name,
                (old is not null && moved ? $"{Format(old.Day)} {old.Time:HH\\:mm} yerine " : "") + $"{Format(a.Day)} {time}");
        });
        return id;
    }

    /// <summary>Geldi, gelmedi, iptal; yanlış basıldıysa yeniden bekliyor.</summary>
    public void SetAppointmentState(long id, AppointmentState state)
    {
        RequireWrite();
        if (!Enum.IsDefined(state)) throw new UserException("Randevunun durumu anlaşılamadı.");
        _db.InTransaction(() =>
        {
            var old = ReadAppointments("a.id = ?", id).FirstOrDefault() ?? throw new UserException("Randevu bulunamadı.");
            if (old.State == state) return;
            if (state is AppointmentState.Came or AppointmentState.Missed && old.Day > Today) throw new UserException("Randevunun günü daha gelmedi.");
            _db.Execute("UPDATE appointment SET state = ?, version = version + 1, updated_by = ?, updated_at = ? WHERE id = ?", state, CurrentUser!.Username, _now(), id);
            Log("Randevu işaretlendi", old.Name, $"{Format(old.Day)} {old.Time:HH\\:mm}: {AppointmentRules.Of(state)}");
            // Bugünün randevusundaki işaret öbür ekranlarda da görünsün; kişi geldiyse ya da işaret geri alındıysa kalksın.
            if (old.EmployeeId is not { } person || old.Day != Today) return;
            if (AppointmentRules.IsAbsence(state)) SetAbsence(person, state);
            else if (state == AppointmentState.Came || AppointmentRules.IsAbsence(old.State)) SetAbsence(person, null);
        });
    }

    public IReadOnlyList<Absence> GetAbsences()
    {
        RequireWrite();
        return _db.Query("SELECT employee_id, state, since, created_by FROM employee_absence", r => new Absence(r.Long(0), (AppointmentState)r.Int(1), r.Date(2), r.Text(3)));
    }

    /// <summary>Çalışanı izinli, raporlu ya da sevkli işaretler; boşsa işaret kalkar.</summary>
    public void SetAbsence(long employeeId, AppointmentState? state)
    {
        RequireWrite();
        if (state is { } s && !AppointmentRules.IsAbsence(s)) throw new UserException("İzinli, raporlu ya da sevkli seçin.");
        var name = GetEmployee(employeeId).Employee.FullName;
        _db.InTransaction(() =>
        {
            var found = GetAbsences().FirstOrDefault(a => a.EmployeeId == employeeId);
            var old = found?.State;
            if (old == state) return;
            // Geçmiş günlerin randevusunda o günkü hâli kalır; bugünkü yeni işareti alır ya da yeniden bekler.
            if (found is not null)
                _db.Execute("UPDATE appointment SET state = ?, version = version + 1 WHERE employee_id = ? AND state = ? AND day >= ? AND day < ?",
                    found.State, employeeId, AppointmentState.Waiting, found.Since, Today);
            _db.Execute("UPDATE appointment SET state = ?, version = version + 1, updated_by = ?, updated_at = ? WHERE employee_id = ? AND day = ? AND state IN (?, ?, ?, ?) AND state <> ?",
                state ?? AppointmentState.Waiting, CurrentUser!.Username, _now(), employeeId, Today,
                AppointmentState.Waiting, AppointmentState.OnLeave, AppointmentState.SickLeave, AppointmentState.Referred, state ?? AppointmentState.Waiting);
            _db.Execute("DELETE FROM employee_absence WHERE employee_id = ?", employeeId);
            if (state is { } set) _db.Execute("INSERT INTO employee_absence (employee_id, state, since, created_by) VALUES (?, ?, ?, ?)", employeeId, set, Today, CurrentUser!.Username);
            Log("Çalışan işaretlendi", name, state is { } now ? AppointmentRules.Of(now) : $"{AppointmentRules.Of(old!.Value)} işareti kalktı");
        });
    }

    /// <summary>Yanlış yazılmış randevuyu siler: hiçbir listede görünmez. Kimin sildiği işlem kayıtlarında durur.</summary>
    public void RemoveAppointment(long id)
    {
        RequireWrite();
        _db.InTransaction(() =>
        {
            var old = ReadAppointments("a.id = ?", id).FirstOrDefault() ?? throw new UserException("Randevu bulunamadı.");
            _db.Execute("UPDATE appointment SET removed_by = ?, removed_at = ? WHERE id = ?", CurrentUser!.Username, _now(), id);
            Log("Randevu silindi", old.Name, $"{Format(old.Day)} {old.Time:HH\\:mm}");
        });
    }

    /// <summary>Masaüstü bildiriminin ilk satırı: bugün kalan randevular. Yalnız sayı ve saat, kimin olduğu yazmaz.</summary>
    private string TodayAppointments()
    {
        var left = ReadAppointments("a.day = ?", Today).Where(a => a.State == AppointmentState.Waiting && a.Time >= TimeOnly.FromDateTime(_now())).ToList();
        return left.Count == 0 ? "" : $"Bugün {left.Count} randevu var, sıradaki {left[0].Time:HH\\:mm}";
    }
}
