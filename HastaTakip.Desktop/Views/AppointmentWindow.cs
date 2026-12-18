using Avalonia.Controls;
using Avalonia.Media;
using HastaTakip.Core;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

/// <summary>Kişi seçme kutusu: adının ya da bölümünün bir kısmı yazılır, listeden seçilir.</summary>
public sealed class PersonBox
{
    private readonly IReadOnlyList<Choice<long>> _people;

    public PersonBox(IHealthService service)
    {
        _people = [.. service.GetEmployees().Select(x => new Choice<long>(x.Employee.Id, $"{x.Employee.FullName} · {x.Employee.DepartmentName}"))];
        Box = new AutoCompleteBox
        {
            ItemsSource = _people, MinimumPrefixLength = 1, MaxDropDownHeight = 320, FilterMode = AutoCompleteFilterMode.Custom,
            ItemFilter = (search, item) => item is Choice<long> person && TurkishText.Matches(search ?? "", person.Text),
        };
    }

    public AutoCompleteBox Box { get; }

    /// <summary>Listeden seçmeden tek kişiye uyan yazı da kabul edilir. Kimse seçilmediyse 0.</summary>
    public long Id
    {
        get
        {
            if (Box.SelectedItem is Choice<long> chosen) return chosen.Value;
            var text = (Box.Text ?? "").Trim();
            var matches = _people.Where(p => TurkishText.Matches(text, p.Text)).Take(2).ToList();
            return matches.Count == 1 && text.Length > 0 ? matches[0].Value : 0;
        }
    }
}

/// <summary>Randevu verme, değiştirme ve erteleme. Kişi belliyse (takipten, aranacaklardan ya da var olan randevudan) adı yazılı gelir.</summary>
public sealed class AppointmentWindow : FormWindow
{
    private const string SaveText = "Kaydet", AnywayText = "Yine de kaydet";
    private static readonly TimeOnly First = new(7, 0), Last = new(20, 0);

    private readonly IHealthService _service;
    private readonly Appointment _input;
    private readonly PersonBox? _person;
    private readonly CalendarDatePicker _day;
    private readonly ComboBox _time, _reason;
    private readonly TextBox _phone, _note;
    private readonly TextBlock _hint;
    private bool _allowClash;

    /// <param name="input">Id 0 ise yeni randevu; gün boşsa bugün.</param>
    /// <param name="time">Takvimde basılan boş saat; yoksa günün ilk boş yarım saati.</param>
    public AppointmentWindow(IHealthService service, Appointment input, TimeOnly? time = null) : base(input.Id == 0 ? "Yeni randevu" : "Randevuyu değiştir", SaveText)
    {
        _service = service;
        _input = input.Day == default ? input with { Day = service.Today } : input;
        if (input.EmployeeId is not null || input.Name.Length > 0)
            Add("Kişi", new TextBlock { Text = input.Department.Length > 0 ? $"{input.Name} · {input.Department}" : input.Name, FontSize = 16, TextWrapping = TextWrapping.Wrap });
        else
        {
            _person = new PersonBox(service);
            _person.Box.PlaceholderText = "Adı soyadı";
            Add("Randevu kime?", _person.Box);
            _person.Box.TextChanged += (_, _) => ShowHint();
            _person.Box.SelectionChanged += (_, _) => ShowHint();
            Opened += (_, _) => _person.Box.Focus();
        }

        // Eski bir güne yeni randevu verilmez; geçmiş bir kaydın notu yine düzeltilebilir.
        _day = new CalendarDatePicker
        {
            SelectedDate = _input.Day.ToDateTime(TimeOnly.MinValue),
            DisplayDateStart = (_input.Day < service.Today ? _input.Day : service.Today).ToDateTime(TimeOnly.MinValue),
        };
        _time = new ComboBox();
        var left = new StackPanel { Children = { new TextBlock { Text = "Gün", Classes = { "label" } }, _day } };
        var right = new StackPanel { Children = { new TextBlock { Text = "Saat", Classes = { "label" } }, _time } };
        Grid.SetColumn(right, 2);
        Add("", new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*"), Children = { left, right } });
        _hint = Add("", new TextBlock { Foreground = (IBrush)Avalonia.Application.Current!.FindResource("Soon")!, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, IsVisible = false });
        _reason = Add("Nedeni", new ComboBox { ItemsSource = AppointmentRules.Reasons, PlaceholderText = "Seçin", SelectedItem = input.Reason.Length > 0 ? input.Reason : null });
        _phone = Add("Telefon ya da dahili (isteğe bağlı)", new TextBox { Text = input.Phone, MaxLength = 30 });
        _note = Add("Not (isteğe bağlı)", new TextBox { Text = input.Note, MaxLength = 500 });

        FillTimes(input.Id != 0 ? input.Time : time);
        _day.SelectedDateChanged += (_, _) => { FillTimes(Time); Again(); ShowHint(); };
        _time.SelectionChanged += (_, _) => Again();
        ShowHint();
    }

    public long Id { get; private set; }
    public DateOnly Day { get; private set; }
    public string Message { get; private set; } = "";

    private TimeOnly? Time => (_time.SelectedItem as Choice<TimeOnly>)?.Value;

    /// <summary>Gün ya da saat değişti: dolu saat onayı yeniden istenir.</summary>
    private void Again()
    {
        _allowClash = false;
        SetAction(SaveText);
    }

    /// <summary>Çeyrek saatler; dolu olanın yanında yazar; kimin olduğu kaydederken söylenir.</summary>
    private void FillTimes(TimeOnly? wanted)
    {
        var day = _day.SelectedDate.ToDate() ?? _service.Today;
        var taken = _service.GetAppointments(day, day).Where(a => a.State == AppointmentState.Waiting && a.Id != _input.Id).ToLookup(a => a.Time);
        var times = new SortedSet<TimeOnly>();
        for (var t = First; t <= Last; t = t.AddMinutes(15)) times.Add(t);
        if (wanted is { } w) times.Add(w);
        var from = day == _service.Today ? TimeOnly.FromDateTime(DateTime.Now) : new TimeOnly(8, 0);
        var choices = times.Select(t => new Choice<TimeOnly>(t, $"{t:HH\\:mm}" + (taken.Contains(t) ? " · dolu" : ""))).ToList();
        _time.ItemsSource = choices;
        _time.SelectedItem = choices.FirstOrDefault(c => c.Value == wanted)
            ?? choices.FirstOrDefault(c => c.Value >= from && c.Value.Minute % 30 == 0 && !taken.Contains(c.Value));
    }

    /// <summary>Kişinin ileride başka randevusu var mı, gün tatil mi.</summary>
    private void ShowHint()
    {
        var lines = new List<string>();
        var person = _input.EmployeeId ?? (_person?.Id is > 0 and var found ? found : null);
        if (person is { } id && _service.GetAppointments(_service.Today, _service.Today.AddYears(1))
                .FirstOrDefault(a => a.EmployeeId == id && a.Id != _input.Id && a.State == AppointmentState.Waiting) is { } other)
            lines.Add($"Bu kişinin zaten randevusu var: {other.Day:dd.MM.yyyy} {other.Time:HH\\:mm}, {other.Reason}.");
        if (_day.SelectedDate.ToDate() is { } day && AppointmentsViewModel.DayOff(day) is { Length: > 0 } off) lines.Add(off + ".");
        _hint.Text = string.Join("\n", lines);
        _hint.IsVisible = lines.Count > 0;
    }

    protected override void Save()
    {
        var input = _input;
        if (_person is not null)
        {
            // Listeden biriyse kartına bağlanır; değilse yazılan adla kaydedilir, seçmesi istenmez.
            input = _person.Id is > 0 and var id ? input with { EmployeeId = id } : input with { Name = _person.Box.Text ?? "" };
        }
        input = input with
        {
            Day = _day.SelectedDate.ToDate() ?? throw new UserException("Günü seçin."), Time = Time ?? throw new UserException("Saati seçin."),
            Reason = _reason.SelectedItem as string ?? "", Phone = _phone.Text ?? "", Note = _note.Text ?? "",
        };
        try { Id = _service.SaveAppointment(input, _allowClash); }
        catch (UserException e) when (e.Message.EndsWith(HealthService.ClashHint, StringComparison.Ordinal))
        {
            _allowClash = true;
            SetAction(AnywayText);
            throw;
        }
        Day = input.Day;
        Message = $"Randevu kaydedildi: {input.Day:dd.MM.yyyy} {input.Time:HH\\:mm}.";
    }
}
