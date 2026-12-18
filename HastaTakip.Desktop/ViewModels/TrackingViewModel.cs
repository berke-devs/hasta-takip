using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using HastaTakip.Core;

namespace HastaTakip.Desktop.ViewModels;

public enum DateBasis { None, Next, Last }

public sealed class EmployeeRow(EmployeeStatus status, Absence? absence = null)
{
    public EmployeeStatus Status { get; } = status;
    public Employee Employee => Status.Employee;
    public long Id => Employee.Id;
    public string Name => Employee.FullName;
    public string Department => Employee.DepartmentName;
    public string DepartmentDetail => Labels.Of(Employee.Collar) + (Employee.VisionCare ? " · görmede dikkat" : "");
    public string Badge => !Employee.Active ? "İşten ayrıldı" : Employee.NewHire ? "Yeni giren" : "";
    public bool HasBadge => Badge.Length > 0;
    public bool HasState => absence is not null;
    public string StateText => absence is null ? "" : AppointmentRules.Of(absence.State);
    public bool IsOnLeave => absence?.State == AppointmentState.OnLeave;
    public bool IsSickLeave => absence?.State == AppointmentState.SickLeave;
    public bool IsReferred => absence?.State == AppointmentState.Referred;
    /// <summary>Kartın açıklaması tek satırda (izleyiciye boş gelir).</summary>
    public string Note => string.Join(" · ", Employee.Note.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    public ExamCell General { get; } = new(status[ExamType.General]);
    public ExamCell ChestXray { get; } = new(status[ExamType.ChestXray]);
    public ExamCell Vision { get; } = new(status[ExamType.Vision]);
    public ExamCell Hearing { get; } = new(status[ExamType.Hearing]);
    public ExamCell WorkAtHeight { get; } = new(status[ExamType.WorkAtHeight]);
}

/// <summary>Üstteki sayı düğmesi: hem özet hem süzgeç. Sayı, düğmeye basınca listede kalacak kişi sayısıdır.</summary>
public sealed partial class StateTile(string title, ExamState? state) : ObservableObject
{
    public string Title { get; } = title;
    public ExamState? State { get; } = state;
    public bool IsOverdue => State == ExamState.Overdue;
    public bool IsSoon => State == ExamState.Soon;
    public bool IsMissing => State == ExamState.Missing;
    public bool IsWaiting => State == ExamState.Requested;

    [ObservableProperty] private int _count;
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class TrackingViewModel : ObservableObject
{
    private static readonly Dictionary<ExamType, string> ShortNames = new()
    {
        [ExamType.General] = "muayene", [ExamType.ChestXray] = "akciğer", [ExamType.Vision] = "görme",
        [ExamType.Hearing] = "işitme", [ExamType.WorkAtHeight] = "yüksekte",
    };

    private readonly IHealthService _service;
    private readonly List<EmployeeRow> _rows = [];
    private bool _loading;

    public TrackingViewModel(IHealthService service)
    {
        _service = service;
        Tiles =
        [
            new("Çalışan", null) { IsSelected = true },
            new("Geciken", ExamState.Overdue),
            new($"{service.Rules.WarningDays} gün içinde", ExamState.Soon),
            new("Hiç yapılmamış", ExamState.Missing),
            new("Sonucu beklenen", ExamState.Requested),
        ];
        _exam = Exams[0];
        _collar = Collars[0];
        _dateBasis = DateBases[0];
        _department = new Choice<long?>(null, "Tüm bölümler");
        _from = new DateTime(service.Today.Year, service.Today.Month, 1);
        _to = _from.Value.AddMonths(1).AddDays(-1);
        View = new DataGridCollectionView(_rows) { Filter = x => Matches((EmployeeRow)x, SelectedState) };
        Reload();
    }

    public StateTile[] Tiles { get; }
    public DataGridCollectionView View { get; }
    /// <summary>Listenin okunduğu andaki değişiklik numarası; sunucudaki ilerlediyse başkası bir şey değiştirmiştir.</summary>
    public long Stamp { get; private set; }
    /// <summary>Listedeki "kaç gün kaldı"ların hesaplandığı gün.</summary>
    public DateOnly Day { get; private set; }
    public bool CanWrite => _service.CanWrite;
    public string TodayText => _service.Today.ToString("d MMMM yyyy dddd", TurkishText.Culture);

    public Choice<ExamType?>[] Exams { get; } =
        [new(null, "Tüm kontroller"), .. Labels.ExamTypes.Select(t => new Choice<ExamType?>(t, Labels.Of(t)))];
    public Choice<Collar?>[] Collars { get; } =
        [new(null, "Tüm yakalar"), new(Core.Collar.Blue, Labels.Of(Core.Collar.Blue)), new(Core.Collar.White, Labels.Of(Core.Collar.White))];
    public Choice<DateBasis>[] DateBases { get; } =
        [new(Desktop.ViewModels.DateBasis.None, "Tarih seçilmedi"), new(Desktop.ViewModels.DateBasis.Next, "Sonraki tarihi"), new(Desktop.ViewModels.DateBasis.Last, "Son yapıldığı tarih")];

    [ObservableProperty] private IReadOnlyList<Choice<long?>> _departments = [];
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private Choice<ExamType?> _exam;
    [ObservableProperty] private Choice<Collar?> _collar;
    [ObservableProperty] private Choice<long?> _department;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDateFilter))] private Choice<DateBasis> _dateBasis;
    [ObservableProperty] private DateTime? _from;
    [ObservableProperty] private DateTime? _to;
    [ObservableProperty] private bool _showLeft;
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _hasFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(HasSingleSelection), nameof(AddExamText))]
    private IReadOnlyList<EmployeeRow> _selection = [];

    public bool HasDateFilter => DateBasis.Value != ViewModels.DateBasis.None;
    public bool HasSelection => Selection.Count > 0;
    public bool HasSingleSelection => Selection.Count == 1;
    public string AddExamText => Selection.Count > 1 ? $"{Selection.Count} kişiye kontrol ekle" : "Kontrol ekle";

    private ExamState? SelectedState => Tiles.First(t => t.IsSelected).State;

    /// <summary>Listede görünen satırlar, ekrandaki sırayla (Excel ve PDF için).</summary>
    public IReadOnlyList<EmployeeRow> VisibleRows => [.. View.Cast<EmployeeRow>()];

    /// <summary>PDF'in başına yazılan süzgeç: "Geciken · Muayene · Montaj".</summary>
    public string FilterText
    {
        get
        {
            var parts = new List<string>();
            if (Tiles.First(t => t.IsSelected) is { State: not null } tile) parts.Add(tile.Title);
            if (Exam.Value is not null) parts.Add(Exam.Text);
            if (Department?.Value is not null) parts.Add(Department.Text);
            if (Collar.Value is not null) parts.Add(Collar.Text);
            if (HasDateFilter && (From is not null || To is not null))
                parts.Add($"{DateBasis.Text} {ExamCell.Text(From.ToDate())} – {ExamCell.Text(To.ToDate())}");
            // Kimlik no PDF'e yazılmaz: rakamla aranınca aranan yazılmaz.
            if (Search.Trim() is { Length: > 0 } search) parts.Add(search.Any(char.IsDigit) ? "kimlik no ile arama" : $"\"{search}\"");
            if (ShowLeft) parts.Add("işten ayrılanlar");
            return parts.Count == 0 ? "Bütün çalışanlar" : string.Join(" · ", parts);
        }
    }

    public DateOnly Today => _service.Today;

    partial void OnSearchChanged(string value) => Apply();
    partial void OnExamChanged(Choice<ExamType?> value) => Apply();
    partial void OnCollarChanged(Choice<Collar?> value) => Apply();
    partial void OnDepartmentChanged(Choice<long?> value) => Apply();
    partial void OnDateBasisChanged(Choice<DateBasis> value) => Apply();
    partial void OnFromChanged(DateTime? value) => Apply();
    partial void OnToChanged(DateTime? value) => Apply();
    partial void OnShowLeftChanged(bool value) => Reload();

    public void Select(StateTile tile)
    {
        foreach (var t in Tiles) t.IsSelected = t == tile;
        Apply();
    }

    public void ClearFilters()
    {
        _loading = true;
        Search = "";
        Exam = Exams[0];
        Collar = Collars[0];
        Department = Departments[0];
        DateBasis = DateBases[0];
        ShowLeft = false;
        foreach (var t in Tiles) t.IsSelected = t == Tiles[0];
        _loading = false;
        Reload();
    }

    /// <summary>Listeyi veritabanından yeniden okur; süzgeçler ve sıralama yerinde kalır.</summary>
    public void Reload()
    {
        if (_loading) return;
        _loading = true;
        // Sunucuya ulaşılamasa da liste kilitli kalmasın: sonraki yenileme yine çalışır.
        try
        {
            var selected = Department?.Value;
            Stamp = _service.GetChangeStamp();
            Day = DateOnly.FromDateTime(DateTime.Now);
            OnPropertyChanged(nameof(TodayText));
            var all = _service.GetDepartments();
            Departments =
            [
                new(null, "Tüm bölümler"),
                .. all.OrderBy(d => d.Name, TurkishText.Comparer).Select(d => new Choice<long?>(d.Id,
                    all.Count(x => x.Name == d.Name) > 1 ? $"{d.Name} ({Labels.Of(d.Collar).ToLower(TurkishText.Culture)})" : d.Name)),
            ];
            Department = Departments.FirstOrDefault(d => d.Value == selected) ?? Departments[0];

            var people = _service.GetEmployees(includeLeft: ShowLeft);
            // İzinli, raporlu, sevkli işareti sağlık bilgisidir: izleyiciye gelmez.
            var absences = CanWrite ? _service.GetAbsences().ToDictionary(a => a.EmployeeId) : [];
            _rows.Clear();
            foreach (var e in people.Where(e => e.Employee.Active != ShowLeft)) _rows.Add(new EmployeeRow(e, absences.GetValueOrDefault(e.Employee.Id)));
        }
        finally { _loading = false; }
        Apply();
    }

    private void Apply()
    {
        if (_loading) return;
        View.Refresh();
        foreach (var tile in Tiles)
        {
            var people = _rows.Where(r => Matches(r, tile.State)).ToList();
            tile.Count = people.Count;
            tile.Detail = tile.State is { } state ? Breakdown(people, state)
                : $"{people.Count(r => r.Employee.Collar == Core.Collar.Blue)} mavi yaka, {people.Count(r => r.Employee.Collar == Core.Collar.White)} beyaz yaka";
        }
        CountText = View.Count == _rows.Count ? $"{View.Count} kişi" : $"{_rows.Count} kişiden {View.Count} tanesi";
        HasFilter = View.Count != _rows.Count || Search.Length > 0 || ShowLeft || HasDateFilter || Exam.Value is not null
            || Collar.Value is not null || Department?.Value is not null || SelectedState is not null;
        IsEmpty = View.Count == 0;
        EmptyText = _rows.Count > 0 ? "Bu süzgeçlere uyan çalışan yok."
            : ShowLeft ? "İşten ayrılan çalışan yok."
            : CanWrite ? "Henüz çalışan eklenmedi. \"Yeni çalışan\" ile başlayın." : "Henüz çalışan eklenmedi.";
    }

    private string Breakdown(List<EmployeeRow> people, ExamState state)
    {
        var parts = Labels.ExamTypes
            .Select(t => (Type: t, Count: people.Count(r => r.Status.Exams.Any(e => e.Type == t && ExamMatches(e, state)))))
            .Where(x => x.Count > 0).Select(x => $"{x.Count} {ShortNames[x.Type]}");
        return string.Join(", ", parts) is { Length: > 0 } text ? text : "kimse yok";
    }

    private bool Matches(EmployeeRow row, ExamState? state)
    {
        var e = row.Employee;
        if (Collar.Value is { } collar && e.Collar != collar) return false;
        if (Department.Value is { } department && e.DepartmentId != department) return false;
        if (Search.Length > 0 && !TurkishText.Matches(Search, e.FullName, e.DepartmentName, e.NationalId, e.Note, row.StateText)) return false;
        if (state is null && !HasDateFilter && Exam.Value is null) return true;
        return row.Status.Exams.Any(x => ExamMatches(x, state));
    }

    /// <summary>Durum, kontrol türü ve tarih aynı kontrolde birlikte aranır: "Kasımda dolan işitme testleri" gibi.</summary>
    private bool ExamMatches(ExamStatus exam, ExamState? state)
    {
        if (exam.State == ExamState.NotRequired) return false;
        if (Exam.Value is { } type && exam.Type != type) return false;
        if (state is { } s && exam.State != s) return false;
        if (!HasDateFilter) return true;
        var date = DateBasis.Value == ViewModels.DateBasis.Next ? exam.Next : exam.Last;
        return date is { } d && !(From.ToDate() > d) && !(To.ToDate() < d);
    }
}
