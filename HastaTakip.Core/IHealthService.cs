using HastaTakip.Core.Import;

namespace HastaTakip.Core;

/// <summary>
/// Ekranların gördüğü veri: ya bu bilgisayardaki dosya (<see cref="HealthService"/>; demo ve geliştirme) ya da sunucu
/// (<see cref="Remote.RemoteHealthService"/>). Yetkiyi her iki durumda da <see cref="HealthService"/> denetler.
/// </summary>
public interface IHealthService : IDisposable
{
    AppUser? CurrentUser { get; }
    bool CanWrite => CurrentUser?.Role is Role.Admin or Role.Health;
    bool IsAdmin => CurrentUser?.Role is Role.Admin;
    ExamRules Rules { get; }
    DateOnly Today { get; }
    StorageInfo GetStorage();

    bool NeedsFirstUser { get; }
    void CreateFirstUser(string username, string fullName, string password);
    void Login(string username, string password);
    void Logout();

    IReadOnlyList<EmployeeStatus> GetEmployees(bool includeLeft = false);
    EmployeeStatus GetEmployee(long id);

    /// <param name="opened">Kartın açıldığı andaki hâli: o zamandan beri başkası değiştirdiyse kayıt reddedilir, onun yazdığı ezilmez.</param>
    long SaveEmployee(Employee input, IReadOnlyDictionary<ExamType, DateOnly>? firstExams = null, Employee? opened = null);
    void SetEmployeeActive(long id, bool active);
    ImportResult ImportEmployees(IReadOnlyList<ImportPerson> people);

    /// <summary>İSG programı dosyasından ne aktarılacağı; hiçbir şey yazmaz.</summary>
    IsgPreview PreviewIsg(IReadOnlyList<IsgKey> people);

    /// <summary>İSG programı formlarını, vesikalıkları ve eksik kimlik numaralarını ekler; dosya parça parça gönderilir.</summary>
    /// <param name="backup">İlk parçada true: yazmadan önce yedek alınır.</param>
    IsgResult ImportIsg(IReadOnlyList<IsgPerson> people, bool backup);

    IReadOnlyList<ExamRecord> GetExams(long employeeId);

    /// <param name="next">Hekim süreden ayrı bir sonraki tarih verdiyse.</param>
    int AddExams(IEnumerable<long> employeeIds, IEnumerable<ExamType> types, DateOnly date, string note, DateOnly? next = null, string reason = "");
    void RemoveExam(long examId);
    int RequestExams(IEnumerable<long> employeeIds, ExamType type, DateOnly? date);
    void CancelRequest(long employeeId, ExamType type);

    /// <summary>Kişinin muayene formları (EK-2), en yenisi başta. Sağlık bilgisi: yalnız yazma yetkisi olan görür.</summary>
    IReadOnlyList<MedicalForm> GetForms(long employeeId);
    /// <summary>Herkesin formları, en yenisi başta.</summary>
    IReadOnlyList<MedicalForm> GetAllForms();
    /// <summary>Çalışanın vesikalığı; yoksa boş.</summary>
    byte[]? GetPhoto(long employeeId);
    /// <summary>Vesikalığı koyar ya da değiştirir; boşsa kaldırır.</summary>
    void SetPhoto(long employeeId, byte[]? image);
    /// <summary>Geciken ve yaklaşan kontrollerin bildirimleri, en yenisi başta.</summary>
    IReadOnlyList<Notice> GetNotices();
    void MarkNotices(IReadOnlyList<string> keys, bool read);
    void DismissNotices(IReadOnlyList<string> keys);
    /// <summary>Kaydedilmemiş, önceki formlardan ve kontrol kayıtlarından doldurulmuş yeni form.</summary>
    MedicalForm NewForm(long employeeId);
    long SaveForm(MedicalForm input);
    void RemoveForm(long formId);

    /// <summary>İki gün arasındaki randevular. Nedeni sağlık bilgisi: yalnız yazma yetkisi olan görür.</summary>
    IReadOnlyList<Appointment> GetAppointments(DateOnly from, DateOnly to);
    long SaveAppointment(Appointment input, bool allowClash);
    void SetAppointmentState(long id, AppointmentState state);
    void RemoveAppointment(long id);

    /// <summary>Şu an izinli, raporlu ya da sevkli olan çalışanlar.</summary>
    IReadOnlyList<Absence> GetAbsences();
    void SetAbsence(long employeeId, AppointmentState? state);

    IReadOnlyList<Department> GetDepartments();
    void SaveDepartment(Department input);
    void SaveRules(ExamRules rules);
    IReadOnlyList<AppUser> GetUsers();
    void SaveUser(AppUser input, string password);
    void ChangeMyPassword(string current, string next);
    IReadOnlyList<AuditEntry> GetAudit(int limit = 2000);
    string Backup(string targetFolder);

    ReminderSettings GetReminders();
    string LastReminderText { get; }
    void SaveReminders(ReminderSettings input, string newPassword);
    Task SendTestMailAsync();
    ReminderNotice GetNotice();

    /// <summary>Çalışan, kontrol, bölüm ya da sürelerde bir şey değiştikçe artar: açık listeler yalnız o zaman yenilenir.</summary>
    long GetChangeStamp();
}

public sealed record StorageInfo(string Folder, string DailyBackupFolder);

/// <summary>Masaüstü bildirimi: yalnız sayılar.</summary>
/// <param name="Enabled">Yönetici sabah denetimini açmış mı.</param>
/// <param name="Time">İlk bildirim saati; 3.1.1 ve öncesi yalnız bunu bilir.</param>
/// <param name="Times">Bildirim saatleri; 3.1.1 ve öncesinin sunucusunda yoktur.</param>
public sealed record ReminderNotice(bool Enabled, TimeOnly Time, IReadOnlyList<string> Lines, bool HasOverdue, IReadOnlyList<TimeOnly>? Times = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<TimeOnly> AllTimes => Times is { Count: > 0 } times ? times : [Time];
}
