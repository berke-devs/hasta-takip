using CommunityToolkit.Mvvm.ComponentModel;
using HastaTakip.Core;

namespace HastaTakip.Desktop.ViewModels;

/// <summary>"Muayene formları" tablosunun bir satırı: formdan öne çıkan bilgiler. Ad ve bölüm kartın bugünkü hâlinden.</summary>
public sealed record FormRow(MedicalForm Form, string Name, string Department, Absence? Absence, EmployeeStatus Status)
{
    /// <summary>Tabloda kısa görünsün diye 3-8. soruların kısa adları.</summary>
    private static readonly Dictionary<string, string> Short = new()
    {
        ["an_hastane"] = "Hastanede yatış", ["an_ameliyat"] = "Ameliyat", ["an_kaza"] = "İş kazası", ["an_meslek"] = "Meslek hastalığı tetkiki",
        ["an_maluliyet"] = "Maluliyet", ["an_tedavi"] = "Süren tedavi", ["an_diger1"] = "Diğer yakınma", ["an_diger2"] = "Diğer hastalık",
    };

    public bool HasState => Absence is not null;
    public string StateText => Absence is null ? "" : AppointmentRules.Of(Absence.State);
    public string StateTip => Absence is null ? "" : $"{Absence.Since:dd.MM.yyyy} günü işaretlendi ({Absence.CreatedBy}). Yeni muayene formu kaydedilince kendiliğinden kalkar.";
    public bool IsOnLeave => Absence?.State == AppointmentState.OnLeave;
    public bool IsSickLeave => Absence?.State == AppointmentState.SickLeave;
    public bool IsReferred => Absence?.State == AppointmentState.Referred;

    public DateOnly Date => Form.Date;
    public string DateText => ExamCell.Text(Form.Date);
    public string BloodGroup => Form["kan_grubu"];
    public string Pressure => Form["fm_ta"];
    public string Bmi => Form[Ek2.Bmi];
    public string Doctor => Form[Ek2.Doctor];

    public string Smoking => Habit(Ek2.Smoking, Form["sigara_adet"] is { Length: > 0 } count ? $"{count} adet/gün" : "", Ek2.SmokingQuit);
    public string Alcohol => Habit(Ek2.Alcohol, Form["alkol_siklik"], Ek2.AlcoholQuit);

    /// <summary>Evet denen yakınma, hastalık ve sorular, açıklamalarıyla (sigara ve alkol kendi sütunlarında): "Ameliyat: Apandisit (2015)".</summary>
    public string Yes => string.Join("; ", Ek2.Answers
        .Where(f => f.Key is not (Ek2.Smoking or Ek2.Alcohol) && Form[f.Key] == Ek2.Yes)
        .Select(f => (Short.TryGetValue(f.Key, out var name) ? name : f.Label) + (Form[f.NoteKey] is { Length: > 0 } note ? $": {note}" : "")));

    public string Conditions => Form[Ek2.Conditions];
    public string ResultTip => Conditions.Length == 0 ? Result : $"{Result}\n{Conditions}".Trim();
    public string Result => WorkConditions.IsUnfit(Conditions) || TurkishText.Fold(Conditions).Contains("kanaat: calisamaz", StringComparison.Ordinal) ? "Çalışamaz" : Form[Ek2.FitIf] is { Length: > 0 } condition ? $"Şartlı: {condition}" : Form[Ek2.FitFor].Length > 0 ? "Elverişli" : "";

    private string Habit(string key, string amount, FormField[] quit) => Form[key] switch
    {
        Ek2.Yes => amount.Length > 0 ? amount : "Evet",
        Ek2.No when quit.Any(f => Form[f.Key].Length > 0) => "Bırakmış",
        var answer => answer,
    };
}

public sealed partial class FormsViewModel : ObservableObject
{
    private readonly IHealthService _service;
    private List<FormRow> _all = [];

    public FormsViewModel(IHealthService service)
    {
        _service = service;
        Reload();
    }

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private IReadOnlyList<FormRow> _rows = [];
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _message = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanClear))]
    private FormRow? _selected;

    public bool HasSelection => Selected is not null;
    public bool CanClear => Selected?.HasState == true;

    /// <summary>Seçili çalışanı izinli, raporlu ya da sevkli işaretler; boşsa işareti kaldırır.</summary>
    public void Mark(AppointmentState? state)
    {
        if (Selected is not { } row) return;
        var message = $"{row.Name}: {(state is { } s ? AppointmentRules.Of(s).ToLower(TurkishText.Culture) : "işaret kaldırıldı")}.";
        try { _service.SetAbsence(row.Form.EmployeeId, state); }
        catch (UserException e) { message = e.Message; }
        Reload();
        Message = message;
    }

    // ---- Takip'teki süzgeçler; tarihte ayrıca formun kendi tarihi, bir de durum ----

    public enum Basis { None, Form, Next, Last }

    public Choice<ExamType?>[] Exams { get; } = [new(null, "Tüm kontroller"), .. Labels.ExamTypes.Select(t => new Choice<ExamType?>(t, Labels.Of(t)))];
    public Choice<Collar?>[] Collars { get; } = [new(null, "Tüm yakalar"), new(Core.Collar.Blue, Labels.Of(Core.Collar.Blue)), new(Core.Collar.White, Labels.Of(Core.Collar.White))];
    public Choice<Basis>[] DateBases { get; } =
        [new(Basis.None, "Tarih seçilmedi"), new(Basis.Form, "Form tarihi"), new(Basis.Next, "Sonraki tarihi"), new(Basis.Last, "Son yapıldığı tarih")];
    public Choice<AppointmentState?>[] States { get; } =
        [new(null, "Tüm durumlar"), .. new[] { AppointmentState.OnLeave, AppointmentState.SickLeave, AppointmentState.Referred }.Select(s => new Choice<AppointmentState?>(s, AppointmentRules.Of(s)))];

    [ObservableProperty] private IReadOnlyList<Choice<long?>> _departments = [];
    [ObservableProperty] private Choice<ExamType?>? _exam;
    [ObservableProperty] private Choice<long?>? _department;
    [ObservableProperty] private Choice<Collar?>? _collar;
    [ObservableProperty] private Choice<AppointmentState?>? _state;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDateFilter))] private Choice<Basis>? _dateBasis;
    [ObservableProperty] private DateTime? _from;
    [ObservableProperty] private DateTime? _to;
    [ObservableProperty] private bool _showLeft;
    [ObservableProperty] private bool _hasFilter;

    private bool _loading;
    public long Stamp { get; private set; }
    private Basis DateKind => DateBasis?.Value ?? Basis.None;
    public bool HasDateFilter => DateKind != Basis.None;

    partial void OnSearchChanged(string value) => Apply();
    partial void OnExamChanged(Choice<ExamType?>? value) => Apply();
    partial void OnDepartmentChanged(Choice<long?>? value) => Apply();
    partial void OnCollarChanged(Choice<Collar?>? value) => Apply();
    partial void OnStateChanged(Choice<AppointmentState?>? value) => Apply();
    partial void OnDateBasisChanged(Choice<Basis>? value) => Apply();
    partial void OnFromChanged(DateTime? value) => Apply();
    partial void OnToChanged(DateTime? value) => Apply();
    partial void OnShowLeftChanged(bool value) => Apply();

    public void ClearFilters()
    {
        _loading = true;
        Search = "";
        (Exam, Department, Collar, State, DateBasis, ShowLeft) = (Exams[0], Departments[0], Collars[0], States[0], DateBases[0], false);
        _loading = false;
        Apply();
    }

    public void Reload()
    {
        _loading = true;
        try
        {
            Stamp = _service.GetChangeStamp();
            var chosen = Department?.Value;
            var all = _service.GetDepartments();
            Departments =
            [
                new(null, "Tüm bölümler"),
                .. all.OrderBy(d => d.Name, TurkishText.Comparer).Select(d => new Choice<long?>(d.Id,
                    all.Count(x => x.Name == d.Name) > 1 ? $"{d.Name} ({Labels.Of(d.Collar).ToLower(TurkishText.Culture)})" : d.Name)),
            ];
            Department = Departments.FirstOrDefault(d => d.Value == chosen) ?? Departments[0];
            Exam ??= Exams[0];
            Collar ??= Collars[0];
            State ??= States[0];
            if (DateBasis is null)
            {
                DateBasis = DateBases[0];
                var today = _service.Today;
                From = new DateTime(today.Year, today.Month, 1);
                To = From.Value.AddMonths(1).AddDays(-1);
            }

            var people = _service.GetEmployees(includeLeft: true).ToDictionary(x => x.Employee.Id);
            var absences = _service.GetAbsences().ToDictionary(a => a.EmployeeId);
            _all = [.. _service.GetAllForms().Where(f => people.ContainsKey(f.EmployeeId)).Select(f =>
            {
                var e = people[f.EmployeeId].Employee;
                return new FormRow(f, e.Active ? e.FullName : $"{e.FullName} (ayrıldı)", e.DepartmentName, absences.GetValueOrDefault(e.Id), people[f.EmployeeId]);
            })];
        }
        finally { _loading = false; }
        Apply();
    }

    /// <summary>Başka bir ekranda ya da bilgisayarda konan izinli, raporlu, sevkli işaretleri; formlar yeniden okunmaz.</summary>
    public void RefreshMarks(long stamp)
    {
        var absences = _service.GetAbsences().ToDictionary(a => a.EmployeeId);
        Stamp = stamp;
        _all = [.. _all.Select(r => r with { Absence = absences.GetValueOrDefault(r.Form.EmployeeId) })];
        Apply();
    }

    /// <summary>Her kişinin yalnız son formu; öncekiler açılan formun "Kayıtlı formlar"ından seçilir.</summary>
    private void Apply()
    {
        if (_loading) return;
        // Liste en yeni form başta gelir: kişinin ilki son formudur.
        var latest = _all.GroupBy(r => r.Form.EmployeeId).Select(g => g.First()).ToList();
        var keep = Selected?.Form.EmployeeId;
        Rows = [.. latest.Where(Matches)];
        Selected = Rows.FirstOrDefault(r => r.Form.EmployeeId == keep);
        HasFilter = Search.Length > 0 || ShowLeft || HasDateFilter || Exam?.Value is not null || Department?.Value is not null || Collar?.Value is not null || State?.Value is not null;
        Summary = $"{latest.Count} kişinin son formu (toplam {_all.Count} form)" + (Rows.Count != latest.Count ? $" · listede {Rows.Count}" : "");
    }

    private bool Matches(FormRow row)
    {
        var e = row.Status.Employee;
        if (ShowLeft && e.Active) return false;
        if (Department?.Value is { } department && e.DepartmentId != department) return false;
        if (Collar?.Value is { } collar && e.Collar != collar) return false;
        if (State?.Value is { } state && row.Absence?.State != state) return false;
        if (Search.Length > 0 && !TurkishText.Matches(Search, row.Name, row.Department, row.StateText, row.BloodGroup, row.Yes, row.Result, row.Conditions, row.Doctor)) return false;
        if (DateKind == Basis.Form && !InRange(row.Date)) return false;
        var examDate = DateKind is Basis.Next or Basis.Last;
        if (Exam?.Value is null && !examDate) return true;
        return row.Status.Exams.Any(x => x.State != ExamState.NotRequired && (Exam?.Value is not { } type || x.Type == type)
            && (!examDate || InRange(DateKind == Basis.Next ? x.Next : x.Last)));
    }

    private bool InRange(DateOnly? date) => date is { } d && !(From.ToDate() > d) && !(To.ToDate() < d);
}
