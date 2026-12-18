using CommunityToolkit.Mvvm.ComponentModel;
using HastaTakip.Core;
using HastaTakip.Core.Remote;

namespace HastaTakip.Desktop.ViewModels;

/// <summary>Ayarlar > Hatırlatma. <paramref name="applyTask"/> Windows'taki görevi yazar; demoda yoktur.</summary>
public sealed partial class ReminderViewModel : ObservableObject
{
    private readonly IHealthService _service;
    private readonly Action<ReminderSettings>? _applyTask;

    public ReminderViewModel(IHealthService service, Action<ReminderSettings>? applyTask)
    {
        _service = service;
        _applyTask = applyTask;
        var s = service.GetReminders();
        Times = [.. Enumerable.Range(14, 23).Select(i => new TimeOnly(i / 2, i % 2 * 30)).Append(s.Time).Distinct().Order().Select(t => new Choice<TimeOnly>(t, t.ToString("HH:mm")))];
        _time = Times.First(t => t.Value == s.Time);
        _enabled = s.Enabled;
        _noticeTimes = ReminderSchedule.Text(s.NoticeTimes);
        Days = [.. ReminderSchedule.Workdays.Select(d => new DayChoice(d, s.MailDays.Contains(d)))];
        _mailEnabled = s.MailEnabled;
        _ownerName = s.OwnerName;
        _ownerMail = s.OwnerMail;
        _host = s.Host;
        _port = s.Port;
        _useTls = s.UseTls;
        _from = s.From;
        _user = s.User;
        Refresh();
    }

    public IReadOnlyList<Choice<TimeOnly>> Times { get; }
    /// <summary>Mailin gideceği iş günleri.</summary>
    public IReadOnlyList<DayChoice> Days { get; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEditMail))] private bool _enabled;
    [ObservableProperty] private string _noticeTimes;
    [ObservableProperty] private Choice<TimeOnly> _time;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEditMail))] private bool _mailEnabled;
    [ObservableProperty] private string _ownerName;
    [ObservableProperty] private string _ownerMail;
    [ObservableProperty] private string _host;
    [ObservableProperty] private decimal? _port;
    [ObservableProperty] private bool _useTls;
    [ObservableProperty] private string _from;
    [ObservableProperty] private string _user;
    [ObservableProperty] private string _password = "";
    [ObservableProperty] private string _passwordHint = "";
    [ObservableProperty] private string _lastText = "";
    [ObservableProperty] private bool _canTest;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _error = "";

    private bool IsRemote => _service is RemoteHealthService;
    public string HintText => IsRemote
        ? "Bildirim, programa girilen her bilgisayarda iş günleri bu saatlerde çıkar; kapatılamaz. Bildirimde ad yazmaz, yalnız kaç kişi olduğu yazar. O saatte bilgisayar kapalıysa açılınca bir kez çıkar."
        : "Program kapalıyken de çalışır. O saatte bilgisayar kapalıysa bildirim Windows oturumu açılınca çıkar. Bildirimde ad yazmaz, yalnız kaç kişi olduğu yazar.";
    public string MailHint => IsRemote
        ? "Maili sunucu gönderir, kimsenin bilgisayarının açık olması gerekmez. Mailde kontrol süresi geçmiş ve yaklaşan bütün çalışanlar yazar: ad, bölüm, kontrol, kaç gün geçtiği ya da kaldığı. Kimlik no, açıklama ve engel durumu yazmaz."
        : "Mailde kontrol süresi geçmiş ve yaklaşan bütün çalışanlar yazar: ad, bölüm, kontrol, kaç gün geçtiği ya da kaldığı. Kimlik no, açıklama ve engel durumu yazmaz.";
    public bool CanEditMail => Enabled && MailEnabled;

    public void Save()
    {
        Message = Error = "";
        try
        {
            var times = ReminderSchedule.ParseTimes(NoticeTimes);
            var days = Days.Where(d => d.IsChecked).Select(d => d.Day).ToList();
            _service.SaveReminders(new ReminderSettings
            {
                Enabled = Enabled, Time = Time.Value, NoticeTimes = times, MailDays = days, MailEnabled = CanEditMail, OwnerName = OwnerName, OwnerMail = OwnerMail,
                Host = Host, Port = (int)(Port ?? 0), UseTls = UseTls, From = From, User = User,
            }, Password);
            Password = "";
            NoticeTimes = ReminderSchedule.Text(times);
            Refresh();
            _applyTask?.Invoke(_service.GetReminders());
            var mail = CanEditMail ? $" Mail: {ReminderSchedule.DayNames(days)} {Time.Text}." : " Mail kapalı.";
            Message = !Enabled ? "Kaydedildi. Hatırlatma kapalı."
                : $"Kaydedildi. Bildirim: iş günleri {NoticeTimes}.{mail}"
                    + (IsRemote ? " Öbür bilgisayarlar yeni saatleri ilk bildirimlerinde ya da programa girince alır."
                        : _applyTask is null ? " Demo olduğu için Windows'a görev yazılmadı." : "");
        }
        catch (UserException e) { Error = e.Message; }
    }

    public async Task SendTest()
    {
        Message = Error = "";
        IsBusy = true;
        try
        {
            await _service.SendTestMailAsync();
            Message = $"Deneme maili gönderildi: {_service.GetReminders().OwnerMail}";
        }
        catch (UserException e) { Error = e.Message; }
        finally { IsBusy = false; }
    }

    private void Refresh()
    {
        var s = _service.GetReminders();
        MailEnabled = s.MailEnabled;
        CanTest = s is { Enabled: true, MailEnabled: true };
        PasswordHint = s.HasPassword ? "Kayıtlı" : "";
        LastText = _service.LastReminderText is { Length: > 0 } last ? $"Son mail: {last}" : "Henüz mail gönderilmedi.";
    }
}

public sealed partial class DayChoice(DayOfWeek day, bool isChecked) : ObservableObject
{
    public DayOfWeek Day { get; } = day;
    public string Text { get; } = TurkishText.Culture.DateTimeFormat.GetDayName(day);
    [ObservableProperty] private bool _isChecked = isChecked;
}
