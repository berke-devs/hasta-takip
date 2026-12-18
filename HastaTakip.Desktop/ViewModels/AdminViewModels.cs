using CommunityToolkit.Mvvm.ComponentModel;
using HastaTakip.Core;
using HastaTakip.Core.Remote;

namespace HastaTakip.Desktop.ViewModels;

public sealed partial class RuleRow(string label, string hint, int value) : ObservableObject
{
    public string Label { get; } = label;
    public string Hint { get; } = hint;
    [ObservableProperty] private decimal? _value = value;
    public int Days => (int)(Value ?? -1);
}

public sealed record RuleGroup(string Title, RuleRow[] Rows);

public sealed record DepartmentRow(Department Department)
{
    public string Name => Department.Name;
    public string Collar => Labels.Of(Department.Collar);
    public string VisionCare => Department.VisionCare ? "Dikkat" : "";
    public string State => Department.Active ? "Açık" : "Kapalı";
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IHealthService _service;

    public SettingsViewModel(IHealthService service, Action<ReminderSettings>? applyTask = null)
    {
        _service = service;
        Reminder = new ReminderViewModel(service, applyTask);
        var storage = service.GetStorage();
        (Folder, DailyFolder) = (storage.Folder, storage.DailyBackupFolder);
        var r = service.Rules;
        Groups =
        [
            new("Muayene",
            [
                new("Erkek", "", r.GeneralMale), new("Kadın, mavi yaka", "vardiyalı", r.GeneralFemaleBlue), new("Kadın, beyaz yaka", "vardiyasız", r.GeneralFemale),
                new("Yeni giren", "cinsiyetten önce gelir", r.GeneralNewHire), new("Engelli", "hepsinden önce gelir", r.GeneralDisabled),
            ]),
            new("Akciğer grafisi", [new("Herkes", "", r.ChestXray)]),
            new("Görme muayenesi", [new("Mavi yaka", "", r.VisionBlue), new("Beyaz yaka", "", r.VisionWhite)]),
            new("İşitme testi", [new("Mavi yaka", "", r.HearingBlue), new("Beyaz yaka", "", r.HearingWhite)]),
            new("Yüksekte çalışma", [new("Yüksekte çalışanlar", "0: bir kez yeter", r.WorkAtHeight)]),
            new("Uyarı", [new("Kaç gün kala yaklaşıyor sayılsın", "", r.WarningDays)]),
        ];
        Reload();
    }

    public ReminderViewModel Reminder { get; }
    public RuleGroup[] Groups { get; }
    public string Folder { get; }
    public string DailyFolder { get; }
    public string BackupText => (_service is RemoteHealthService
        ? "Sunucu her gün kendiliğinden yedek alır ve son 30 yedeği saklar. Bunlar sunucuda durur; sunucu bozulursa"
        : "Program her gün ilk açılışta kendiliğinden yedek alır ve son 30 yedeği saklar. Bunlar bu bilgisayarda durur; bilgisayar bozulursa")
        + " kaybolmaması için ara sıra başka bir yere de yedek alın.";

    [ObservableProperty] private IReadOnlyList<DepartmentRow> _departments = [];
    [ObservableProperty] private string _rulesMessage = "";
    [ObservableProperty] private string _rulesError = "";
    [ObservableProperty] private string _backupMessage = "";

    public void Reload() => Departments = [.. _service.GetDepartments().Select(d => new DepartmentRow(d))];

    public void SaveRules()
    {
        RulesMessage = RulesError = "";
        try
        {
            _service.SaveRules(new ExamRules
            {
                GeneralMale = Groups[0].Rows[0].Days, GeneralFemaleBlue = Groups[0].Rows[1].Days, GeneralFemale = Groups[0].Rows[2].Days,
                GeneralNewHire = Groups[0].Rows[3].Days, GeneralDisabled = Groups[0].Rows[4].Days,
                ChestXray = Groups[1].Rows[0].Days,
                VisionBlue = Groups[2].Rows[0].Days, VisionWhite = Groups[2].Rows[1].Days,
                HearingBlue = Groups[3].Rows[0].Days, HearingWhite = Groups[3].Rows[1].Days,
                WorkAtHeight = Groups[4].Rows[0].Days, WarningDays = Groups[5].Rows[0].Days,
            });
            RulesMessage = "Süreler kaydedildi. Sonraki tarihler yeni sürelerle hesaplanıyor; ayrı sonraki tarih yazılmış kontrollerde yazılan tarih geçerli.";
        }
        catch (UserException e) { RulesError = e.Message; }
    }

    public void Backup(string folder) => BackupMessage = $"Yedek alındı: {_service.Backup(folder)}";
}

public sealed partial class AuditViewModel : ObservableObject
{
    private readonly IReadOnlyList<AuditEntry> _all;

    public AuditViewModel(IHealthService service)
    {
        _all = service.GetAudit();
        _entries = _all;
    }

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private IReadOnlyList<AuditEntry> _entries;

    partial void OnSearchChanged(string value) =>
        Entries = value.Length == 0 ? _all : [.. _all.Where(a => TurkishText.Matches(value, a.User, a.Action, a.Subject, a.Detail))];
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IHealthService _service;
    private readonly Shell _shell;
    private TrackingViewModel? _tracking;

    public MainViewModel(IHealthService service, bool demo, Shell shell)
    {
        _service = service;
        _shell = shell;
        IsDemo = demo;
        _page = _tracking = new TrackingViewModel(service);
        _userName = service.CurrentUser!.FullName;
    }

    public bool IsDemo { get; }
    public bool IsAdmin => _service.IsAdmin;
    /// <summary>Muayene formlarını yalnız sağlık personeli ve yönetici görür.</summary>
    public bool CanWrite => _service.CanWrite;
    public string RoleText => Labels.Of(_service.CurrentUser!.Role);

    [ObservableProperty] private string _userName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OnTracking), nameof(OnAppointments), nameof(OnForms), nameof(OnUsers), nameof(OnAudit), nameof(OnSettings))]
    private object _page;

    public bool OnTracking => Page is TrackingViewModel;
    public bool OnAppointments => Page is AppointmentsViewModel;
    public bool OnForms => Page is FormsViewModel;
    public bool OnUsers => Page is UsersViewModel;
    public bool OnAudit => Page is AuditViewModel;
    public bool OnSettings => Page is SettingsViewModel;

    /// <summary>Ayarlar ve Kullanıcılar'da yazılıp kaydedilmemiş olabilir: bildirimden gelince sayfa değişmez, program yalnız öne gelir.</summary>
    public bool MayLeavePage => !OnSettings && !OnUsers;

    public void ShowTracking()
    {
        // Süre, bölüm ya da uyarı günü değişmiş olabilir: sayfa yeniden kurulur.
        if (!OnTracking) Page = _tracking = new TrackingViewModel(_service);
        else _tracking!.Reload();
    }

    /// <summary>Bildirimden gelindi: süzgeçler temizlenir, yalnız gecikenler kalır.</summary>
    public void ShowOverdue()
    {
        ShowTracking();
        _tracking!.ClearFilters();
        _tracking.Select(_tracking.Tiles.First(t => t.IsOverdue));
    }

    public void ShowAppointments() => Page = new AppointmentsViewModel(_service);
    public void ShowForms() => Page = new FormsViewModel(_service);

    // ---- Zil kutusu ----

    public System.Collections.ObjectModel.ObservableCollection<NoticeRow> Notices { get; } = [];
    public bool HasNotices => Notices.Count > 0;
    public int UnreadCount => Notices.Count(n => !n.IsRead);
    public bool HasUnread => UnreadCount > 0;
    /// <summary>Zilin rozeti: okunmamış sayısı, çoksa "99+".</summary>
    public string Badge => UnreadCount > 99 ? "99+" : UnreadCount.ToString();
    public string BellTip => HasUnread ? $"Bildirimler: {UnreadCount} okunmamış" : "Bildirimler";

    /// <summary>Sunucudan gelen bildirimlerle kutuyu yeniler.</summary>
    public void ShowNotices(IReadOnlyList<Notice> notices)
    {
        Notices.Clear();
        foreach (var notice in notices) Notices.Add(new NoticeRow(notice));
        NoticesChanged();
    }

    public void NoticesChanged()
    {
        OnPropertyChanged(nameof(HasNotices));
        OnPropertyChanged(nameof(UnreadCount));
        OnPropertyChanged(nameof(HasUnread));
        OnPropertyChanged(nameof(Badge));
        OnPropertyChanged(nameof(BellTip));
    }

    public void ShowUsers() => Page = new UsersViewModel(_service);
    public void ShowAudit() => Page = new AuditViewModel(_service);
    public void ShowSettings() => Page = new SettingsViewModel(_service, _shell.ApplyTask);

    public void RefreshUser()
    {
        UserName = _service.CurrentUser!.FullName;
        OnPropertyChanged(nameof(RoleText));
        OnPropertyChanged(nameof(IsAdmin));
        OnPropertyChanged(nameof(CanWrite));
    }
}
