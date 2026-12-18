using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HastaTakip.Core;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

public partial class MainWindow : Window
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);

    private readonly IHealthService _service = null!;
    private readonly Shell _shell = new();
    private bool _loggedOut;

    public MainWindow() => InitializeComponent();

    public MainWindow(IHealthService service, Shell shell, bool startOverdue = false, bool demo = false) : this()
    {
        _service = service;
        _shell = shell;
        DataContext = Model = new MainViewModel(service, demo, shell);
        if (startOverdue) Model.ShowOverdue();
        _shell.Tray?.Keep(this);
        Greet();

        var poll = new DispatcherTimer(PollInterval, DispatcherPriority.Background, async (_, _) => 
        {
            Greet();
            await RefreshIfChanged();
            await RefreshNoticesIfChanged();
            RemindAppointments();
        });
        Opened += async (_, _) => await RefreshNoticesIfChanged();
        NoticePopup.Closed += (_, _) => _popupClosedAt = DateTime.Now;
        poll.Start();
        Closed += (_, _) =>
        {
            poll.Stop();
            _appointmentNotice?.Close();
            if (!_loggedOut) _service.Logout();
        };

        // Bayram ve resmî tatil kutlaması üst şeritte geçer; gün dönünce kendiliğinden çıkar ve kalkar.
        void Greet()
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            Greeting.Text = demo ? Holidays.Sample(today) : Holidays.Message(today);
        }
    }

    public MainViewModel Model { get; } = null!;
    public IHealthService Service => _service;

    /// <summary>Başka bir kullanıcı bir şey değiştirdiyse ya da gün döndüyse (program hep açık durur) listeyi yeniler. Açık kart ya da pencere varken dokunmaz.</summary>
    public async Task RefreshIfChanged()
    {
        if (OwnedWindows.Count > 0) return;
        if (Model.Page is AppointmentsViewModel appointments)
        {
            try
            {
                var current = await Ask(_service.GetChangeStamp);
                if ((current != appointments.Stamp || appointments.Today != DateOnly.FromDateTime(DateTime.Now)) && Model.Page == appointments && OwnedWindows.Count == 0) appointments.Reload();
            }
            catch (UserException) { }
            return;
        }
        if (Model.Page is FormsViewModel forms)
        {
            try
            {
                var current = await Ask(_service.GetChangeStamp);
                if (current != forms.Stamp && Model.Page == forms && OwnedWindows.Count == 0) forms.RefreshMarks(current);
            }
            catch (UserException) { }
            return;
        }
        if (Model.Page is not TrackingViewModel list) return;
        try
        {
            // Sunucuya sorarken ekran beklemesin; bu bilgisayardaki dosya ise yalnız ekranın iş parçacığından okunur.
            var stamp = _service is HealthService ? _service.GetChangeStamp() : await Task.Run(_service.GetChangeStamp);
            if ((stamp != list.Stamp || list.Day != DateOnly.FromDateTime(DateTime.Now)) && Model.Page == list && OwnedWindows.Count == 0) RefreshList();
        }
        catch (UserException) { } // sunucuya ulaşılamadı: kullanıcı bir iş yapınca zaten görür
    }

    private void RefreshList() => this.GetVisualDescendants().OfType<TrackingView>().FirstOrDefault()?.RefreshInPlace();

    // ---- Zil kutusu ----

    private long _noticeStamp = -1;
    private DateTime _noticeAt, _popupClosedAt;

    /// <summary>Sunucuya sorarken ekran beklemesin; bu bilgisayardaki dosya ise yalnız ekranın iş parçacığından okunur.</summary>
    private Task<T> Ask<T>(Func<T> call) => _service is HealthService ? Task.FromResult(call()) : Task.Run(call);
    private Task Run(Action action) => Ask(() => { action(); return true; });

    /// <summary>Bir şey değiştiyse ya da beş dakika geçtiyse (gün dönmüş olabilir) bildirimleri yeniler; kutu açıkken satırlar kaymasın diye dokunmaz.</summary>
    private async Task RefreshNoticesIfChanged()
    {
        if (NoticePopup.IsOpen) return;
        try
        {
            var stamp = await Ask(_service.GetChangeStamp);
            if (stamp == _noticeStamp && DateTime.Now - _noticeAt < TimeSpan.FromMinutes(5)) return;
            var notices = await Ask(_service.GetNotices);
            var today = DateOnly.FromDateTime(DateTime.Now);
            _todays = _service.CanWrite ? await Ask(() => _service.GetAppointments(today, today)) : [];
            if (NoticePopup.IsOpen) return;
            Model.ShowNotices(notices);
            (_noticeStamp, _noticeAt) = (stamp, DateTime.Now);
        }
        catch (UserException) { } // sunucuya ulaşılamadı: zil eski hâliyle kalır
    }

    // ---- Yaklaşan randevu ----

    private IReadOnlyList<Appointment> _todays = [];
    private readonly HashSet<(long, TimeOnly)> _reminded = [];
    private NoticeWindow? _appointmentNotice;

    /// <summary>Yaklaşan randevuyu bir kez haber verir; program aşağıda simgedeyken de çıkar.</summary>
    private void RemindAppointments()
    {
        var now = DateTime.Now;
        var near = _todays.Where(a => a.State == AppointmentState.Waiting && a.Day.ToDateTime(a.Time) is var at && at > now && at - now <= AppointmentRules.Ahead
            && _reminded.Add((a.Id, a.Time))).ToList();
        if (near.Count == 0) return;
        _appointmentNotice?.Close();
        _appointmentNotice = new NoticeWindow("Randevu yaklaşıyor", near.Select(a => $"{a.Time:HH\\:mm}  {a.Name}" + (a.Department.Length > 0 ? $", {a.Department}" : "")), "",
            OpenAppointments, "Randevuları aç");
        _appointmentNotice.Show();
    }

    private void OpenAppointments()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        // Açık bir kart ya da yazılmış ayar varsa yarım kalan iş bozulmasın: yalnız öne gelir.
        if (OwnedWindows.Count == 0 && Model.MayLeavePage) Model.ShowAppointments();
        (OwnedWindows.LastOrDefault() ?? this).Activate();
    }

    private async void Bell_Click(object? sender, RoutedEventArgs e)
    {
        // Kutu açıkken zile basmak onu kapatır (dışarı tıklama kutuyu zaten kapattı; yeniden açılmasın).
        if (DateTime.Now - _popupClosedAt < TimeSpan.FromMilliseconds(300)) return;
        _noticeStamp = -1;
        await RefreshNoticesIfChanged();
        NoticePopup.IsOpen = true;
    }

    private async Task Mark(IReadOnlyList<NoticeRow> rows, bool read)
    {
        var changed = rows.Where(r => r.IsRead != read).ToList();
        if (changed.Count == 0) return;
        foreach (var row in changed) row.IsRead = read;
        Model.NoticesChanged();
        try { await Run(() => _service.MarkNotices([.. changed.Select(r => r.Key)], read)); }
        catch (UserException) { }
    }

    private static NoticeRow? RowOf(object? sender) => (sender as Control)?.DataContext as NoticeRow;

    /// <summary>Satıra basmak bildirimi okundu yapar ve kişinin kartını açar.</summary>
    private async void Notice_Tapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null || RowOf(sender) is not { } row) return;
        NoticePopup.IsOpen = false;
        await Mark([row], true);
        var window = new EmployeeWindow(_service, row.Notice.EmployeeId);
        await window.ShowDialog(this);
        if (window.Changed) RefreshList();
        _noticeStamp = -1;
        await RefreshNoticesIfChanged();
    }

    private async void NoticeRead_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (RowOf(sender) is { } row) await Mark([row], !row.IsRead);
    }

    private async void NoticeDismiss_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (RowOf(sender) is not { } row) return;
        Model.Notices.Remove(row);
        Model.NoticesChanged();
        try { await Run(() => _service.DismissNotices([row.Key])); }
        catch (UserException) { }
    }

    private async void MarkAll_Tapped(object? sender, TappedEventArgs e) => await Mark([.. Model.Notices], true);

    private void ShowOverdue_Tapped(object? sender, TappedEventArgs e)
    {
        NoticePopup.IsOpen = false;
        Model.ShowOverdue();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.F5) return;
        e.Handled = true;
        if (Model.Page is AppointmentsViewModel appointments) appointments.Reload();
        else RefreshList();
    }

    private void Tracking_Click(object? sender, RoutedEventArgs e) => Model.ShowTracking();
    private void Appointments_Click(object? sender, RoutedEventArgs e) => Model.ShowAppointments();
    private void Forms_Click(object? sender, RoutedEventArgs e) => Model.ShowForms();
    private void Users_Click(object? sender, RoutedEventArgs e) => Model.ShowUsers();
    private void Audit_Click(object? sender, RoutedEventArgs e) => Model.ShowAudit();
    private void Settings_Click(object? sender, RoutedEventArgs e) => Model.ShowSettings();

    private async void Password_Click(object? sender, RoutedEventArgs e)
    {
        var window = new PasswordWindow(_service);
        await window.ShowDialog(this);
        if (!window.Saved || _shell.Settings is not { Password.Length: > 0 } settings) return;
        settings.Password = window.NewPassword;
        settings.Save();
    }

    private void Logout_Click(object? sender, RoutedEventArgs e)
    {
        _service.Logout();
        _loggedOut = true;
        if (_shell.Settings is { Password.Length: > 0 } settings)
        {
            settings.Password = ""; // çıkan, bir dahaki açılışta kendiliğinden girmek istemiyordur
            settings.Save();
        }
        var login = new LoginWindow(_service, _shell);
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = login;
        login.Show();
        Close();
    }
}
