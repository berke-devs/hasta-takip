namespace HastaTakip.Core;

public enum NoticeKind
{
    Overdue = 1,
    Soon = 2,
}

/// <summary>
/// Zil kutusundaki bir bildirim: çalışanın bir kontrolü gecikti ya da yaklaştı. Bildirim takipteki durumdan çıkar, ayrıca yazılmaz:
/// kontrol girilince kendiliğinden kalkar. Okundu ve kaldırıldı bilgisi kullanıcıya göre saklanır; anahtar kişi, kontrol, sonraki tarih ve
/// türden oluştuğu için yaklaşan kontrol gecikince ya da tarihi değişince bildirim yeniden okunmamış gelir.
/// </summary>
/// <param name="Since">Bildirimin düştüğü gün: gecikende sonraki tarihin ertesi, yaklaşanda uyarı süresinin başladığı gün.</param>
public sealed record Notice(string Key, long EmployeeId, string Name, string Department, ExamType Type, NoticeKind Kind,
    DateOnly Next, int DaysLeft, DateOnly Since, bool IsRead);

public sealed partial class HealthService
{
    private const int MaxNoticeKeys = 5000;

    /// <summary>Çalışmakta olanların geciken ve yaklaşan kontrolleri, en yeni düşen başta. Kaldırılanlar gelmez.</summary>
    public IReadOnlyList<Notice> GetNotices()
    {
        RequireUser();
        var states = _db.Query("SELECT notice_key, is_read, dismissed FROM notice_state WHERE user_id = ?",
                r => (Key: r.Text(0), Read: r.Bool(1), Dismissed: r.Bool(2)), CurrentUser!.Id)
            .ToDictionary(x => x.Key);
        var warning = Rules.WarningDays;
        var list = new List<Notice>();
        foreach (var person in ReadEmployees(includeLeft: false))
            foreach (var exam in person.Exams)
            {
                NoticeKind? kind = exam.State switch { ExamState.Overdue => NoticeKind.Overdue, ExamState.Soon => NoticeKind.Soon, _ => null };
                if (kind is not { } k || exam.Next is not { } next || exam.DaysLeft is not { } left) continue;
                var key = $"{person.Employee.Id}:{(int)exam.Type}:{next:yyyyMMdd}:{(int)k}";
                states.TryGetValue(key, out var state);
                if (state.Dismissed) continue;
                var since = k == NoticeKind.Overdue ? next.AddDays(1) : next.AddDays(-warning);
                list.Add(new Notice(key, person.Employee.Id, person.Employee.FullName, person.Employee.DepartmentName, exam.Type, k, next, left, since, state.Read));
            }
        return [.. list.OrderByDescending(n => n.Since).ThenBy(n => n.Kind).ThenBy(n => n.Name, TurkishText.Comparer)];
    }

    /// <summary>Bildirimleri bu kullanıcı için okundu (ya da okunmadı) işaretler.</summary>
    public void MarkNotices(IReadOnlyList<string> keys, bool read) => SetNoticeState(keys,
        "INSERT INTO notice_state (user_id, notice_key, is_read) VALUES (?, ?, ?) ON CONFLICT (user_id, notice_key) DO UPDATE SET is_read = excluded.is_read",
        read);

    /// <summary>Bildirimi bu kullanıcının kutusundan kaldırır; kontrolün durumu değişirse yenisi gelir.</summary>
    public void DismissNotices(IReadOnlyList<string> keys) => SetNoticeState(keys,
        "INSERT INTO notice_state (user_id, notice_key, is_read, dismissed) VALUES (?, ?, ?, 1) ON CONFLICT (user_id, notice_key) DO UPDATE SET dismissed = 1, is_read = 1",
        true);

    private void SetNoticeState(IReadOnlyList<string> keys, string sql, bool read)
    {
        RequireUser();
        if (keys.Count > MaxNoticeKeys || keys.Any(k => k.Length is 0 or > 40)) throw new UserException("Bildirim bulunamadı.");
        var user = CurrentUser!.Id;
        _db.InTransaction(() =>
        {
            foreach (var key in keys.Distinct()) _db.Execute(sql, user, key, read);
        });
    }
}
