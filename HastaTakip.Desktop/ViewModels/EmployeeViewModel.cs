using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HastaTakip.Core;

namespace HastaTakip.Desktop.ViewModels;

/// <summary>Yeni çalışanın bilinen son kontrolü. Boş bırakılan "yapılmadı" sayılır; eski programdaki gibi bugünle dolu gelmez.</summary>
public sealed partial class FirstExam(ExamType type) : ObservableObject
{
    public ExamType Type { get; } = type;
    public string Label { get; } = Labels.Of(type);
    [ObservableProperty] private DateTime? _date;
    [ObservableProperty] private bool _isVisible = type != ExamType.WorkAtHeight;
}

/// <summary>
/// Bir kontrolün kaç günde bir isteneceği. Kutuya kuraldaki süre kendiliğinden gelir (yeni girende 120 gibi); hekim bu kişiye daha kısa ya da
/// uzun süre verdiyse değiştirilir, sonraki tarih o süreyle hesaplanır.
/// </summary>
public sealed partial class PeriodLine(ExamType type) : ObservableObject
{
    public ExamType Type { get; } = type;
    public string Label { get; } = Labels.Of(type);

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsCustom))] private string _text = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsCustom), nameof(RuleText), nameof(Placeholder))] private int _ruleDays;
    [ObservableProperty] private bool _isVisible = true;
    /// <summary>Bu kontrol işaretli tarihte yapıldı mı? Kayıtlıysa işaretli gelir ve kilitlenir.</summary>
    [ObservableProperty] private bool _done;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanTick), nameof(DoneText), nameof(DoneTip))] private bool _recorded;

    public bool CanTick => !Recorded;
    public string DoneText => Recorded ? "Kayıtlı" : "Yapıldı";
    public string DoneTip => Recorded ? "Bu tarihte takipte kayıtlı" : "Yapıldıysa işaretleyin; kaydedince takipte yapılmış olur";
    /// <summary>Kaydedilince takibe girecek mi?</summary>
    public bool Pending => Done && !Recorded && IsVisible;

    private int? Rule => RuleDays > 0 ? RuleDays : null;
    public int? Days => int.TryParse(Text.Trim(), out var days) ? days : null;
    public bool IsValid => Text.Trim().Length == 0 || Days is > 0;
    /// <summary>Kuraldan ayrı mı? Boş kutu kuraldır.</summary>
    public bool IsCustom => Text.Trim().Length > 0 && Days != Rule;
    public string RuleText => Rule is { } days ? $"kuralda {days}" : "kuralda tekrar yok";
    public string Placeholder => Rule?.ToString() ?? "yok";

    /// <summary>Kaydedilecek değer: kuraldan ayrıysa gün, değilse boş.</summary>
    public int? Custom => IsCustom ? Days : null;

    [RelayCommand]
    public void Reset() => Text = Rule?.ToString() ?? "";
}

public sealed record ExamLine(string Label, string Last, ExamCell Cell);

/// <param name="Record">Boşsa satır, sonucu beklenen istektir.</param>
public sealed record HistoryLine(ExamType Type, string Date, string Detail, bool CanRemove, ExamRecord? Record)
{
    public HistoryLine(ExamRecord r, bool canRemove) : this(r.Type, ExamCell.Text(r.Date),
        r.CreatedBy + (r.Next is null ? "" : $" · sonraki {ExamCell.Text(r.Next)}") + (r.Note.Length > 0 ? $" · {r.Note}" : ""), canRemove, r) { }

    public HistoryLine(ExamStatus request, bool canRemove) : this(request.Type, request.RequestedOn is null ? "Tarihsiz" : ExamCell.Text(request.RequestedOn),
        $"İstendi, sonucu bekleniyor · {request.RequestedBy}", canRemove, null) { }

    public string Label => Labels.Of(Type);
    /// <summary>Periyodik değilse: yer değişikliği, işe dönüş, diğer.</summary>
    public string Reason => Record?.Reason ?? "";
    public bool HasReason => Reason.Length > 0;
    public string RemoveTip => Record is null ? "İsteği kaldır" : "Yanlış girilen kontrolü kaldır";
}

public sealed partial class EmployeeViewModel : ObservableObject
{
    private readonly IHealthService _service;
    private readonly IReadOnlyList<Department> _all;
    private Employee _saved;

    public EmployeeViewModel(IHealthService service, long id)
    {
        _service = service;
        _all = service.GetDepartments();
        _saved = id == 0 ? new Employee() : service.GetEmployee(id).Employee;
        _examDate = service.Today;
        FirstExams = [.. Labels.ExamTypes.Select(t => new FirstExam(t))];
        Periods = [.. Labels.ExamTypes.Select(t => new PeriodLine(t))];
        Fill(_saved);
        RefreshExams();
    }

    public bool IsNew => _saved.Id == 0;
    public bool IsExisting => !IsNew;
    public long Id => _saved.Id;
    public bool CanWrite => _service.CanWrite;
    public bool CanAddExam => CanWrite && IsExisting;
    public bool ShowsPrivate => CanWrite;
    public string Title => IsNew ? "Yeni çalışan" : _saved.FullName;
    public string Subtitle => IsNew ? "Bilgileri girin, sonra kaydedin."
        : $"{_saved.DepartmentName}, {Labels.Of(_saved.Collar).ToLower(TurkishText.Culture)}{(_saved.Active ? "" : " · işten ayrıldı")}";
    public string ActiveText => _saved.Active ? "İşten ayrıldı olarak işaretle" : "İşe geri al";
    public bool IsActive => _saved.Active;
    public bool VisionCare => Department?.Value.VisionCare ?? false;
    public string DepartmentHint => Collar is null ? "Önce yaka tipi" : "Seçin";
    public FirstExam[] FirstExams { get; }
    public PeriodLine[] Periods { get; }

    private DateOnly _examDate;
    private IReadOnlyList<ExamRecord> _records = [];

    /// <summary>"Yapıldı" işaretlenen kontrolün tarihi: kartta bugün, muayene formunda formun tarihi.</summary>
    public DateOnly ExamDate
    {
        get => _examDate;
        set
        {
            _examDate = value;
            MarkRecorded();
            OnPropertyChanged(nameof(PeriodsHint));
        }
    }

    /// <summary>Takipteki kayda yazılacak not (muayene formundan gelince "Muayene formu").</summary>
    public string ExamNote { get; set; } = "";

    /// <summary>Son kayıtta takibe giren kontroller, iletiye eklenir: ", muayene takipte yapıldı olarak işaretlendi".</summary>
    public string ExamsAdded { get; private set; } = "";

    public string PeriodsHint =>
        $"Yapılan kontrolü işaretleyin; kaydedince takipte {(ExamDate == _service.Today ? "bugün" : $"{ExamCell.Text(ExamDate)} tarihinde")} yapılmış olur. " +
        "Aralık kuraldaki süreyle gelir; hekim bu kişiye farklı süre verdiyse değiştirin.";

    /// <summary>Kaydedilince takibe girecek "Yapıldı" işareti var mı?</summary>
    public bool HasTicks => Periods.Any(p => p.Pending);

    /// <summary>Başka bir forma geçilince: bekleyen işaretler o formun tarihine kaymasın.</summary>
    public void ClearTicks()
    {
        foreach (var line in Periods) if (!line.Recorded) line.Done = false;
    }

    /// <summary>İşaretli tarihte kayıtlı olan kontrol işaretli ve kilitli; tarih değişince bekleyen işaretler kalır.</summary>
    private void MarkRecorded()
    {
        foreach (var line in Periods)
        {
            var was = line.Recorded;
            line.Recorded = _records.Any(x => x.Type == line.Type && x.Date == _examDate);
            line.Done = line.Recorded || line.Done && !was;
        }
    }

    public Choice<Gender>[] Genders { get; } = [new(Core.Gender.Female, Labels.Of(Core.Gender.Female)), new(Core.Gender.Male, Labels.Of(Core.Gender.Male))];
    public Choice<Collar>[] Collars { get; } = [new(Core.Collar.Blue, Labels.Of(Core.Collar.Blue)), new(Core.Collar.White, Labels.Of(Core.Collar.White))];

    [ObservableProperty] private string _firstName = "";
    [ObservableProperty] private string _lastName = "";
    [ObservableProperty] private string _nationalId = "";
    [ObservableProperty] private Choice<Gender>? _gender;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(DepartmentHint))] private Choice<Collar>? _collar;
    [ObservableProperty] private IReadOnlyList<Choice<Department>> _departments = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VisionCare))] private Choice<Department>? _department;
    [ObservableProperty] private DateTime? _hireDate;
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private bool _disabled;
    [ObservableProperty] private bool _newHire;
    [ObservableProperty] private bool _worksAtHeight;
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private IReadOnlyList<ExamLine> _exams = [];
    [ObservableProperty] private IReadOnlyList<HistoryLine> _history = [];
    [ObservableProperty] private bool _hasHistory;

    partial void OnCollarChanged(Choice<Collar>? value)
    {
        // Yalnız seçilen yakanın açık bölümleri; kayıtlı bölüm sonradan kapatılmış olsa da görünür.
        Departments = value is null ? []
            : [.. _all.Where(d => d.Collar == value.Value && (d.Active || d.Id == _saved.DepartmentId)).Select(d => new Choice<Department>(d, d.Name))];
        Department = Departments.FirstOrDefault(d => d.Value.Id == Department?.Value.Id);
        ShowRules();
    }

    partial void OnGenderChanged(Choice<Gender>? value) => ShowRules();
    partial void OnNewHireChanged(bool value) => ShowRules();
    partial void OnDisabledChanged(bool value) => ShowRules();

    /// <summary>Kural değişince (yeni giren işaretlenince 120 gibi) kuraldan ayrılmamış kutular yeni süreyi alır.</summary>
    private void ShowRules()
    {
        if (Periods is null) return; // kurulurken
        var rules = _service.Rules;
        var e = Build();
        foreach (var line in Periods)
        {
            var custom = line.IsCustom;
            line.RuleDays = rules.RuleDays(e, line.Type);
            if (!custom) line.Reset();
        }
    }

    partial void OnWorksAtHeightChanged(bool value)
    {
        Periods[(int)ExamType.WorkAtHeight - 1].IsVisible = value;
        var row = FirstExams[(int)ExamType.WorkAtHeight - 1];
        row.IsVisible = value;
        if (!value) row.Date = null;
    }

    private void Fill(Employee e)
    {
        FirstName = e.FirstName;
        LastName = e.LastName;
        NationalId = e.NationalId;
        Gender = Genders.FirstOrDefault(g => g.Value == e.Gender);
        Collar = Collars.FirstOrDefault(c => c.Value == e.Collar);
        Department = Departments.FirstOrDefault(d => d.Value.Id == e.DepartmentId);
        HireDate = e.HireDate.ToTime();
        Note = e.Note;
        Disabled = e.Disabled;
        NewHire = e.NewHire;
        WorksAtHeight = e.WorksAtHeight;
        var rules = _service.Rules;
        foreach (var line in Periods)
        {
            line.RuleDays = rules.RuleDays(e, line.Type);
            if (e.DaysFor(line.Type) is { } days) line.Text = days.ToString();
            else line.Reset();
        }
        Periods[(int)ExamType.WorkAtHeight - 1].IsVisible = e.WorksAtHeight;
    }

    private Employee Build()
    {
        var e = _saved with
        {
        FirstName = FirstName, LastName = LastName, NationalId = NationalId, Gender = Gender?.Value ?? 0, Collar = Collar?.Value ?? 0,
        DepartmentId = Department?.Value.Id ?? 0, HireDate = HireDate.ToDate(), Note = Note, Disabled = Disabled, NewHire = NewHire, WorksAtHeight = WorksAtHeight,
        };
        foreach (var line in Periods ?? []) e = e.WithDays(line.Type, line.Type == ExamType.WorkAtHeight && !WorksAtHeight ? null : line.Custom);
        return e;
    }

    public bool IsDirty => CanWrite && (Build() != _saved || IsNew && FirstExams.Any(x => x.Date is not null) || Periods.Any(p => p.Pending));

    /// <summary>Kartı kaydeder; "Yapıldı" işaretlenen kontroller <see cref="ExamDate"/> tarihiyle takibe girer.</summary>
    public bool Save()
    {
        if (Periods.FirstOrDefault(p => p.IsVisible && !p.IsValid) is { } wrong)
        {
            Error = $"{wrong.Label} aralığını gün sayısı olarak yazın.";
            return false;
        }
        var ticked = Periods.Where(p => p.Pending).Select(p => p.Type).ToList();
        ExamsAdded = "";
        try
        {
            var wasNew = IsNew;
            var first = wasNew ? FirstExams.Where(x => x.Date is not null && x.IsVisible).ToDictionary(x => x.Type, x => x.Date.ToDate()!.Value) : null;
            foreach (var type in ticked) first?[type] = ExamDate;
            var id = _service.SaveEmployee(Build(), first, wasNew ? null : _saved);
            // Eklendi: ardından okuma ağ yüzünden olmasa da ikinci Kaydet aynı kişiyi yeniden eklemesin.
            if (wasNew) _saved = Build() with { Id = id };
            _saved = _service.GetEmployee(id).Employee;
            // Sunucu boşlukları atar, kimlik no'yu büyük harfe çevirir (pasaport no): kayıttan sonra kart "değişti" görünmesin.
            FirstName = _saved.FirstName;
            LastName = _saved.LastName;
            NationalId = _saved.NationalId;
            Note = _saved.Note;
            if (!wasNew && ticked.Count > 0) _service.AddExams([id], ticked, ExamDate, ExamNote);
            if (ticked.Count > 0)
            {
                List<string> names = [.. ticked.Select(t => Labels.Of(t).ToLower(TurkishText.Culture))];
                var list = names.Count == 1 ? names[0] : $"{string.Join(", ", names[..^1])} ve {names[^1]}";
                ExamsAdded = $", {list} takipte yapıldı olarak işaretlendi";
            }
            RefreshExams();
            Error = "";
            return true;
        }
        catch (UserException e)
        {
            Error = e.Message;
            return false;
        }
    }

    public Employee Saved => _saved;

    /// <summary>Kart başka pencerede (muayene formunda) değiştiyse yeniden okur.</summary>
    public void Reload()
    {
        if (IsNew) return;
        _saved = _service.GetEmployee(Id).Employee;
        Fill(_saved);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
        RefreshExams();
    }

    public void RefreshExams()
    {
        if (IsNew) return;
        var exams = _service.GetEmployee(Id).Exams;
        Exams = [.. exams.Select(x => new ExamLine(Labels.Of(x.Type), x.Last is null ? "Kayıt yok" : ExamCell.Text(x.Last), new ExamCell(x)))];
        _records = _service.GetExams(Id);
        History = [.. exams.Where(x => x.State == ExamState.Requested).Select(x => new HistoryLine(x, CanWrite)), .. _records.Select(x => new HistoryLine(x, CanWrite))];
        HasHistory = History.Count > 0;
        MarkRecorded();
    }
}
