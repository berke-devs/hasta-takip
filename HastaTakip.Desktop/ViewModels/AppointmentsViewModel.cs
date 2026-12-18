using CommunityToolkit.Mvvm.ComponentModel;
using HastaTakip.Core;

namespace HastaTakip.Desktop.ViewModels;

/// <summary>Günün bir satırı: randevu ya da boş saat.</summary>
public sealed record AppointmentRow(DateOnly Day, TimeOnly Time, Appointment? Appointment, bool Late)
{
    public bool IsFree => Appointment is null;
    public bool HasState => Appointment is not null;
    public string DayText => Day.ToString("dd.MM.yyyy ddd", TurkishText.Culture);
    public string TimeText => Time.ToString("HH:mm", TurkishText.Culture);
    public string Name => Appointment?.Name ?? "boş";
    public string Department => Appointment is null ? "" : Appointment.EmployeeId is null ? "Listede yok" : Appointment.Department;
    public string Reason => Appointment?.Reason ?? "";
    public string Phone => Appointment?.Phone ?? "";
    public string Note => Appointment?.Note ?? "";
    public string StateText => Appointment is null ? "" : Late ? "Geldi mi?" : AppointmentRules.Of(Appointment.State);
    public bool IsWaiting => Appointment?.State == AppointmentState.Waiting && !Late;
    public bool IsCame => Appointment?.State == AppointmentState.Came;
    public bool IsMissed => Appointment?.State == AppointmentState.Missed;
    public bool IsCancelled => Appointment?.State == AppointmentState.Cancelled;
    public bool IsOnLeave => Appointment?.State == AppointmentState.OnLeave;
    public bool IsSickLeave => Appointment?.State == AppointmentState.SickLeave;
    public bool IsReferred => Appointment?.State == AppointmentState.Referred;
}

public sealed partial class AppointmentsViewModel : ObservableObject
{
    private const int Back = 90, Ahead = 365;
    private static readonly TimeOnly DayStart = new(8, 0), DayEnd = new(18, 0);

    private readonly IHealthService _service;
    private IReadOnlyList<Appointment> _all = [];
    private bool _loading;

    public AppointmentsViewModel(IHealthService service)
    {
        _service = service;
        _date = service.Today.ToDateTime(TimeOnly.MinValue);
        Reload();
    }

    public long Stamp { get; private set; }
    public DateOnly Today { get; private set; }
    public DateOnly Day => Date.ToDate() ?? Today;

    [ObservableProperty] private DateTime? _date;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _showFree = true;
    /// <summary>Gün yerine yeniden aranacaklar.</summary>
    [ObservableProperty] private bool _calling;
    [ObservableProperty] private IReadOnlyList<AppointmentRow> _rows = [];
    [ObservableProperty] private string _dayTitle = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _callText = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _showsDay = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMark), nameof(CanUndo), nameof(CanOpenForm), nameof(CanChange), nameof(ChangeText))]
    private AppointmentRow? _selected;

    private AppointmentState? State => Selected?.Appointment?.State;
    public bool CanMark => State == AppointmentState.Waiting;
    public bool CanUndo => State is { } s && s != AppointmentState.Waiting;
    public bool CanOpenForm => Selected?.Appointment?.EmployeeId is not null;
    public bool CanChange => Selected?.Appointment is not null;
    public string ChangeText => CanUndo ? "Yeniden randevu ver" : "Değiştir / ertele";

    public void Reload()
    {
        Stamp = _service.GetChangeStamp();
        var today = _service.Today;
        // Program gece de açık kaldıysa ve dünün sayfası duruyorsa bugüne geçer.
        if (Today != default && today != Today && Day == Today) SetQuietly(() => Date = today.ToDateTime(TimeOnly.MinValue));
        Today = today;
        _all = _service.GetAppointments(Today.AddDays(-Back), Today.AddDays(Ahead));
        Apply();
    }

    private void SetQuietly(Action change)
    {
        _loading = true;
        change();
        _loading = false;
    }

    partial void OnDateChanged(DateTime? value)
    {
        if (_loading) return;
        SetQuietly(() => (Calling, Search) = (false, ""));
        Message = "";
        Apply();
    }

    partial void OnSearchChanged(string value) { if (_loading) return; Message = ""; Apply(); }
    partial void OnShowFreeChanged(bool value) => Apply();
    partial void OnCallingChanged(bool value)
    {
        if (_loading) return;
        SetQuietly(() => Search = "");
        Message = "";
        Apply();
    }

    /// <summary>O günü gösterir; arama ve aranacaklar listesi kapanır.</summary>
    public void Go(DateOnly day)
    {
        SetQuietly(() => (Date, Calling, Search) = (day.ToDateTime(TimeOnly.MinValue), false, ""));
        Message = "";
        Apply();
    }

    private AppointmentRow Row(Appointment a, TimeOnly now) =>
        new(a.Day, a.Time, a, a.State == AppointmentState.Waiting && (a.Day < Today || (a.Day == Today && (now - a.Time).TotalMinutes > 15 && now > a.Time)));

    private void Apply()
    {
        var keep = Selected;
        var now = TimeOnly.FromDateTime(DateTime.Now);
        var search = Search ?? "";
        var call = AppointmentRules.ToCall(_all, Today);
        CallText = call.Count == 0 ? "Aranacaklar" : $"Aranacaklar ({call.Count})";
        ShowsDay = search.Trim().Length == 0 && !Calling;
        if (search.Trim().Length > 0)
        {
            Rows = [.. _all.Where(a => TurkishText.Matches(search, a.Name, a.Department, a.Phone, a.Reason)).OrderByDescending(a => a.Day).ThenBy(a => a.Time).Select(a => Row(a, now))];
            DayTitle = "Arama";
            Summary = $"{Rows.Count} randevu (son {Back} gün ve ilerisi)";
        }
        else if (Calling)
        {
            Rows = [.. call.Select(a => Row(a, now))];
            DayTitle = "Aranacaklar";
            Summary = call.Count == 0 ? "Yeniden aranacak kimse yok."
                : "Gelmeyenler, izinli ve raporlu olanlar, günü geçtiği hâlde işaretlenmeyenler. Yeni randevu verilince ya da kişi gelince listeden çıkar.";
        }
        else ShowDay(now);
        Selected = keep is null ? null : Rows.FirstOrDefault(r => keep.Appointment is { } a ? r.Appointment?.Id == a.Id : r.IsFree && (r.Day, r.Time) == (keep.Day, keep.Time));
    }

    private void ShowDay(TimeOnly now)
    {
        IReadOnlyList<Appointment> booked = Day >= Today.AddDays(-Back) && Day <= Today.AddDays(Ahead) ? [.. _all.Where(a => a.Day == Day)] : _service.GetAppointments(Day, Day);
        var rows = booked.Select(a => Row(a, now)).ToList();
        if (ShowFree && Day >= Today)
            for (var slot = DayStart; slot < DayEnd; slot = slot.AddMinutes(30))
            {
                var end = slot.AddMinutes(30);
                if ((Day > Today || end > now) && !booked.Any(a => a.State is not (AppointmentState.Cancelled or AppointmentState.OnLeave or AppointmentState.SickLeave) && a.Time >= slot && a.Time < end)) rows.Add(new AppointmentRow(Day, slot, null, false));
            }
        Rows = [.. rows.OrderBy(r => r.Time).ThenBy(r => r.IsFree)];
        DayTitle = Day.ToString("d MMMM yyyy dddd", TurkishText.Culture) + (Day.DayNumber - Today.DayNumber) switch { 0 => " (bugün)", 1 => " (yarın)", -1 => " (dün)", _ => "" };
        int Count(AppointmentState state) => booked.Count(a => a.State == state);
        var total = booked.Count - Count(AppointmentState.Cancelled);
        Summary = total == 0 ? "Randevu yok"
            : $"{total} randevu: {Count(AppointmentState.Came)} geldi, {Count(AppointmentState.Waiting)} bekliyor, {Count(AppointmentState.Missed)} gelmedi"
                + string.Concat(new[] { AppointmentState.OnLeave, AppointmentState.SickLeave, AppointmentState.Referred }.Where(s => Count(s) > 0).Select(s => $", {Count(s)} {AppointmentRules.Of(s).ToLower(TurkishText.Culture)}"));
        if (DayOff(Day) is { Length: > 0 } off) Summary += $" · {off}";
    }

    /// <summary>Gün hafta sonu ya da resmî tatilse uyarısı.</summary>
    public static string DayOff(DateOnly day) => Holidays.In(day.Year).FirstOrDefault(h => day >= h.Start && day <= h.End) is { } holiday ? $"Dikkat: {holiday.Name}"
        : day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "Dikkat: hafta sonu" : "";

    public void Mark(AppointmentState state)
    {
        if (Selected?.Appointment is not { } a) return;
        var message = $"{a.Name}: {AppointmentRules.Of(state).ToLower(TurkishText.Culture)}.";
        try { _service.SetAppointmentState(a.Id, state); }
        catch (UserException e) { message = e.Message; }
        Reload();
        Message = message;
    }

    public void Remove(Appointment a)
    {
        var message = $"{a.Name}: {a.Day:dd.MM.yyyy} {a.Time:HH\\:mm} randevusu silindi.";
        try { _service.RemoveAppointment(a.Id); }
        catch (UserException e) { message = e.Message; }
        Reload();
        Message = message;
    }

    /// <summary>Kayıttan sonra: randevunun günü açılır ve satırı seçilir.</summary>
    public void ShowSaved(long id, DateOnly day, string message)
    {
        Reload();
        Go(day);
        Selected = Rows.FirstOrDefault(r => r.Appointment?.Id == id);
        Message = message;
    }
}
