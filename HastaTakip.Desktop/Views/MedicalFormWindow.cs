using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using HastaTakip.Core;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

/// <summary>
/// Çalışan ve muayene formu (EK-2) tek pencerede. Yeni çalışan bu pencereyle eklenir: ilk sayfa çalışan kartıdır, kalanı işe giriş
/// muayenesi. Form kâğıttaki sırayla yedi kısa adıma bölünür; her adım tek konudur, istenen adıma soldan geçilir, her an kaydedilebilir.
/// Yeni formda kişisel bilgiler kişinin önceki formundan, işyeri ve hekim son formdan gelir.
/// </summary>
public sealed class MedicalFormWindow : Window
{
    private static readonly IBrush Line = new SolidColorBrush(Color.Parse("#D6CDD3"));
    private static readonly IBrush Faint = new SolidColorBrush(Color.Parse("#ECE5E9"));
    private static readonly IBrush Ground = new SolidColorBrush(Color.Parse("#F6F3F5"));
    private static readonly IBrush PlumSoft = new SolidColorBrush(Color.Parse("#F3E4EC"));
    private static readonly IBrush PlumDeep = new SolidColorBrush(Color.Parse("#3A0621"));
    private static readonly IBrush Plum = new SolidColorBrush(Color.Parse("#5E0B36"));

    private sealed record Step(string Title, string Hint, Control Content, string[] Counted);

    private readonly IHealthService _service;
    private readonly EmployeeViewModel _card;
    private readonly EmployeeFields _cardView;
    private readonly Dictionary<string, (Func<string> Get, Action<string> Set)> _fields = [];
    /// <summary>Yanıta göre açılıp kapanan kutular (Evet denince açıklama, sigarada bıraktıysa/içiyorsa).</summary>
    private readonly List<Action> _sync = [];
    private readonly List<Step> _steps = [];
    private readonly List<(Button Button, TextBlock Count)> _nav = [];
    private readonly TextBlock _title = new() { Classes = { "title" }, FontSize = 23, Foreground = PlumDeep, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _subtitle = new() { Foreground = PlumDeep, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _forms = new() { MinWidth = 250 };
    private readonly StackPanel _formPicker = new() { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _pageTitle = new() { Classes = { "section" }, FontSize = 21 };
    private readonly TextBlock _pageHint = new() { Classes = { "soft" }, Margin = new Thickness(0, 3, 0, 18) };
    private readonly ContentControl _page = new();
    private readonly ScrollViewer _scroll = new() { Padding = new Thickness(32, 22, 32, 24) };
    private readonly CalendarDatePicker _date = new();
    private readonly TextBox _doctor = new() { MaxLength = 100, PlaceholderText = "Ad soyad" };
    private readonly StackPanel _firstExams = new() { Spacing = 8 };
    private readonly TextBlock _error = new() { Classes = { "error" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _message = new() { Foreground = Plum, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _remove = new() { Content = "Formu kaldır", Classes = { "quiet" } };
    private readonly Button _active = new() { Classes = { "quiet" } };
    private readonly Button _back = new() { Content = "‹  Geri", Classes = { "secondary" } };
    private readonly Button _next = new() { Content = "İleri  ›", Classes = { "secondary" } };
    private readonly Button _previous = new() { Classes = { "secondary" }, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Button _pdf = new() { Content = "PDF al", Classes = { "secondary" }, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Button _summary = new() { Content = "Özet PDF", Classes = { "secondary" }, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Button _close = new() { Content = "Kapat", Classes = { "secondary" } };
    private readonly Button _save = new() { Content = "Kaydet", Classes = { "primary" } };
    private readonly Image _photoImage = new() { Stretch = Stretch.UniformToFill, IsVisible = false };
    private readonly Button _photoRemove = new() { Content = "Kaldır", Classes = { "quiet" }, IsVisible = false };
    /// <summary>Vesikalık çalışanındır, formun değil: hangi form açılırsa açılsın aynı fotoğraf; kaydedince karta yazılır.</summary>
    private byte[]? _photo, _photoSaved;
    private MedicalForm _form = null!;
    /// <summary>Kişinin kayıtlı formları, en yenisi başta.</summary>
    private IReadOnlyList<MedicalForm> _savedForms = [];
    private string _autoFitFor = "";
    /// <summary>Kutudaki indeksin ait olduğu boy ve kilo.</summary>
    private (string Height, string Weight) _bmiOf = ("", "");
    private int _current;
    private bool _loading, _closeAnyway;

    /// <param name="employeeId">0: yeni çalışan.</param>
    /// <param name="formId">Açılacak kayıtlı form; 0 ise kişinin son formu.</param>
    /// <param name="newForm">Kayıtlı form yerine yeni, boş bir formla açılır.</param>
    public MedicalFormWindow(IHealthService service, long employeeId, long formId = 0, bool newForm = false)
    {
        _service = service;
        _card = new EmployeeViewModel(service, employeeId);
        _cardView = new EmployeeFields { DataContext = _card };
        Width = 1290;
        Height = 840;
        MinWidth = 1180;
        MinHeight = 620;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        BuildSteps();
        _photoSaved = employeeId == 0 ? null : service.GetPhoto(employeeId);
        UsePhoto(_photoSaved);
        _scroll.Content = new StackPanel { Children = { _pageTitle, _pageHint, _page } };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("236,*") };
        body.Children.Add(Navigation());
        body.Children.Add(At(_scroll, 1));
        Content = new DockPanel { Children = { Docked(Header(), Dock.Top), Docked(Bottom(), Dock.Bottom), body } };

        _date.DisplayDateEnd = service.Today.ToDateTime(TimeOnly.MinValue);
        _forms.SelectionChanged += Forms_SelectionChanged;
        _remove.Click += Remove_Click;
        _active.Click += Active_Click;
        _pdf.Click += async (_, _) => await OpenPdf(summary: false);
        _summary.Click += async (_, _) => await OpenPdf(summary: true);
        ToolTip.SetTip(_pdf, "Bu formu (EK-2) bilgileriyle PDF olarak açar; açılan pencereden yazdırılır ya da kaydedilir");
        ToolTip.SetTip(_summary, "Bu formun tek sayfalık özetini (kimlik bilgileri ve hekimin kararı) PDF olarak açar");
        _save.Click += (_, _) => Save();
        _close.Click += (_, _) => Close();
        _date.SelectedDateChanged += (_, _) =>
        {
            _card.ExamDate = _date.SelectedDate.ToDate() ?? _service.Today;
            if (!_loading) Refresh();
        };
        _back.Click += (_, _) => ShowStep(_current - 1);
        _next.Click += (_, _) => ShowStep(_current + 1);
        _card.PropertyChanged += Card_PropertyChanged;
        Opened += (_, _) => { if (_card.IsNew) _cardView.FocusFirst(); };

        IReadOnlyList<MedicalForm> saved = employeeId == 0 ? [] : service.GetForms(employeeId);
        ShowList(saved, (newForm ? null : saved.FirstOrDefault(f => f.Id == formId) ?? saved.FirstOrDefault()) ?? service.NewForm(employeeId));
        ShowStep(0);
    }

    /// <summary>Kapandığında listenin yenilenmesi gerekiyor mu?</summary>
    public bool Changed { get; private set; }
    public string Message { get; private set; } = "";
    /// <summary>Yeni çalışan kaydedildiyse onun numarası.</summary>
    public long EmployeeId => _card.Id;
    protected override Type StyleKeyOverride => typeof(Window);

    // ---- Pencerenin çerçevesi ----

    private Control Header()
    {
        var create = new Button { Content = "Yeni form", Classes = { "secondary" }, VerticalAlignment = VerticalAlignment.Bottom };
        create.Click += New_Click;
        _formPicker.Children.Add(Labeled("Kayıtlı formlar", _forms));
        _formPicker.Children.Add(create);
        _formPicker.Children.Add(_previous);
        _previous.Click += Previous_Click;
        ToolTip.SetTip(_previous, "Yakınmalar, sorular, fizik muayene ve laboratuvarın boş alanlarını önceki muayeneden doldurur; yazdıklarınız değişmez");
        _sync.Add(() =>
        {
            var previous = PreviousForm();
            _previous.IsEnabled = previous is not null;
            _previous.Content = previous is null ? "Önceki muayenesi yok" : $"Önceki muayeneden doldur ({ExamCell.Text(previous.Date)})";
        });
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        grid.Children.Add(new StackPanel { Children = { _title, _subtitle }, VerticalAlignment = VerticalAlignment.Center });
        grid.Children.Add(At(_formPicker, 1, new Thickness(24, 0, 0, 0)));
        // Yeni çalışanın formunda da durur: basınca önce kaydedilir.
        grid.Children.Add(At(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Bottom, Children = { _pdf, _summary } }, 2, new Thickness(10, 0, 0, 0)));
        return new Border { Background = PlumSoft, Padding = new Thickness(28, 14), Child = grid };
    }

    private Control Navigation()
    {
        var list = new StackPanel { Spacing = 3 };
        for (var i = 0; i < _steps.Count; i++)
        {
            var index = i;
            var count = new TextBlock { FontSize = 12, Opacity = 0.8 };
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
            content.Children.Add(new TextBlock { Text = (i + 1).ToString(), FontWeight = FontWeight.SemiBold });
            content.Children.Add(At(new TextBlock { Text = _steps[i].Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, 1));
            Grid.SetRow(count, 1);
            content.Children.Add(At(count, 1));
            var button = new Button { Classes = { "step" }, Content = content };
            button.Click += (_, _) => ShowStep(index);
            list.Children.Add(button);
            _nav.Add((button, count));
        }
        return new Border
        {
            Background = Ground, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(12, 18),
            Child = new ScrollViewer { Content = list },
        };
    }

    private Control Bottom()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        grid.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _active, _remove } });
        grid.Children.Add(At(new Panel { Children = { _message, _error }, Margin = new Thickness(16, 0) }, 1));
        grid.Children.Add(At(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _back, _next } }, 2));
        grid.Children.Add(At(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _close, _save } }, 3, new Thickness(28, 0, 0, 0)));
        return new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(28, 14), Child = grid };
    }

    // ---- Adımlar ----

    private void BuildSteps()
    {
        string[] Keys(params IEnumerable<FormField>[] groups) => [.. groups.SelectMany(g => g).Select(f => f.Key)];

        // 1. Kimlik: çalışan kartı ve formun kişisel bilgileri
        var identity = new Grid { ColumnDefinitions = new ColumnDefinitions("390,44,*") };
        identity.Children.Add(new StackPanel { Spacing = 10, Children = { SubHeading("Çalışan kartı", top: false), _cardView } });
        identity.Children.Add(At(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                SubHeading("Formdaki diğer bilgiler", top: false),
                Columns(2, Ek2.Personal.Where(f => f.Key != "adres").Select(f => Labeled(f.Label, Text(f.Key)))),
                Labeled("Ev adresi", Text("adres")),
                SubHeading("Vesikalık"),
                PhotoBlock(),
            },
        }, 2));
        Add("Kimlik", "Ad, kimlik no, bölüm ve yaka tipi çalışan kartına da yazılır. Sağdakiler bir önceki formdan gelir; değiştiyse düzeltin.", identity);

        // 2. Özgeçmiş
        Add("Özgeçmiş ve aşılar", "Bilinmeyenleri boş bırakabilirsiniz. Buradakiler kişinin sonraki formlarına kendiliğinden geçer.", Stack(
            SubHeading("Daha önce çalıştığı yerler (bugünden geçmişe doğru)", top: false),
            Columns(3, Ek2.PastJobs.SelectMany((row, i) => row.Select(f => i == 0 ? Labeled(f.Label, Text(f.Key)) : (Control)Text(f.Key)))),
            SubHeading("Özgeçmiş"),
            Columns(2, Ek2.Background.Select(f => Labeled(f.Label, Text(f.Key)))),
            SubHeading("Bağışıklama"),
            Columns(3, Ek2.Vaccines.Select(f => (Control)new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("110,Auto"),
                Children = { new TextBlock { Text = f.Label, VerticalAlignment = VerticalAlignment.Center }, At(Choice(f.Key, Ek2.Have, Ek2.HaveNot), 1) },
            })),
            SubHeading("Soygeçmiş"),
            Columns(4, Ek2.Family.Select(f => Labeled(f.Label, Text(f.Key))))));

        // 3. Anamnezin ilk iki sorusu: yakınmalar ve teşhis konulan hastalıklar, yan yana
        var complaints = new StackPanel { Children = { SubHeading(Ek2.ComplaintsTitle, top: false) } };
        foreach (var f in Ek2.Complaints) complaints.Children.Add(Ask(f));
        var diseases = new StackPanel { Children = { SubHeading(Ek2.DiseasesTitle, top: false) } };
        foreach (var f in Ek2.Diseases) diseases.Children.Add(Ask(f));
        var twoColumns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,36,*") };
        twoColumns.Children.Add(complaints);
        twoColumns.Children.Add(At(diseases, 2));
        var first = Keys(Ek2.Complaints, Ek2.Diseases);
        Add("Yakınmalar ve hastalıklar", "Her madde için Hayır ya da Evet seçin. Evet seçince açıklama kutusu açılır.",
            Stack(FillButton("Boş olanları \"Hayır\" yap", first, Ek2.No), twoColumns), first);

        // 4. Anamnezin 3-10. soruları
        var questions = new StackPanel();
        foreach (var f in Ek2.Questions)
        {
            questions.Children.Add(Ask(f));
            if (f.Key == Ek2.Smoking) questions.Children.Add(Habit(f.Key, Ek2.SmokingQuit, Ek2.SmokingNow));
            else if (f.Key == Ek2.Alcohol) questions.Children.Add(Habit(f.Key, Ek2.AlcoholQuit, Ek2.AlcoholNow));
        }
        var rest = Keys(Ek2.Questions);
        Add("Diğer sorular", "Sigara ve alkolde Evet seçince ne kadar içtiği, Hayır seçince bıraktıysa ne zaman bıraktığı sorulur.",
            Stack(FillButton("Boş olanları \"Hayır\" yap", rest, Ek2.No), questions), rest);

        // 5. Fizik muayene
        var height = Text(Ek2.Height);
        var weight = Text(Ek2.Weight);
        var bmi = Text(Ek2.Bmi);
        bmi.IsReadOnly = true;
        bmi.IsTabStop = false;
        ToolTip.SetTip(bmi, "Boy ve kilodan kendiliğinden hesaplanır.");
        void Compute()
        {
            if (_loading) return;
            // TextChanged form yüklendikten sonra da gelir: boy ve kilo değişmediyse kayıtlı indeks olduğu gibi kalır.
            var now = (height.Text ?? "", weight.Text ?? "");
            if (now == _bmiOf) return;
            _bmiOf = now;
            bmi.Text = Ek2.BodyMassIndex(now.Item1, now.Item2);
        }
        height.TextChanged += (_, _) => Compute();
        weight.TextChanged += (_, _) => Compute();
        var physical = Keys(Ek2.Physical, Ek2.Vitals);
        Add("Fizik muayene", "Bulgu yoksa düğmeyle boş olanların hepsine \"Normal Fiziksel Muayene\" yazılır; farklı olanı sonra düzeltin.", Stack(
            FillButton($"Boş olanlara \"{Ek2.Normal}\" yaz", Keys(Ek2.Physical), Ek2.Normal),
            Columns(2, Ek2.Physical.Select(f => Labeled(Plain(f.Label), Text(f.Key)))),
            SubHeading("Ölçümler"),
            Columns(5, [Labeled("Tansiyon (TA)", Text("fm_ta")), Labeled("Nabız (Nb)", Text("fm_nb")), Labeled("Boy (cm)", height),
                Labeled("Kilo (kg)", weight), Labeled("Beden kitle indeksi", bmi)])), physical);

        // 6. Laboratuvar
        Add("Laboratuvar", "Radyolojik analiz ve odyometre, kayıtlı son akciğer grafisi ve işitme testi tarihleriyle gelir.",
            Columns(3, Ek2.Lab.Select(f => Labeled(Plain(f.Label), Text(f.Key)))));

        // 7. Sonuç, tarih ve hekim
        var workplace = new Expander
        {
            Header = "İşyeri bilgileri (formun başına yazılır, bir önceki formdan gelir)", HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 18, 0, 0),
            Content = Stack(
                Columns(2, Ek2.Workplace.Take(2).Select(f => Labeled(f.Label, Text(f.Key)))),
                Labeled(Ek2.Workplace[2].Label, Text(Ek2.Workplace[2].Key)),
                Columns(3, Ek2.Workplace.Skip(3).Select(f => Labeled(f.Label, Text(f.Key))))),
        };
        foreach (var exam in _card.FirstExams.Where(x => x.Type != ExamType.General)) _firstExams.Children.Add(FirstExamRow(exam));
        var known = Stack(
            SubHeading("Daha önce yapılan kontroller"),
            Soft("Formun tarihinde yapılanlar ilk adımda \"Yapıldı\" diye işaretlenir. Daha önce yapıldıysa tarihini buraya girin; boş olan listede \"Yapılmadı\" görünür."),
            _firstExams);
        _sync.Add(() => known.IsVisible = _card.IsNew);
        var fitFor = Sentence("1-", Text(Ek2.FitFor, 340), "işinde bedenen ve ruhen çalışmaya elverişlidir.");
        var fitIf = Sentence("2-", Text(Ek2.FitIf, 340), "şartıyla çalışmaya elverişlidir.");
        var unfit = Soft("\"Çalışmaya devam edemez\" seçili: PDF'te bu iki satıra \"(-)\" yazılır.");
        _sync.Add(() =>
        {
            unfit.IsVisible = WorkConditions.IsUnfit(_fields[Ek2.Conditions].Get());
            fitFor.IsEnabled = fitIf.IsEnabled = !unfit.IsVisible;
        });
        Add("Sonuç ve imza", "Tarih ve hekim PDF'in altına yazılır.", Stack(
            Columns(2, [Labeled("Muayene tarihi", _date), Labeled("İşyeri hekimi", _doctor)]),
            SubHeading("Sonuç"),
            fitFor, fitIf, unfit,
            Soft("Şart yoksa ikinci satırı boş bırakın; formda \"(-)\" yazar."),
            SubHeading("Çalışma koşulları"),
            Soft("Gerekenleri seçin; seçili olana yeniden basınca boşalır. Seçilenler PDF'te sonucun altına yazılır."),
            Conditions(),
            known, workplace));
    }

    private void Add(string title, string hint, Control content, string[]? counted = null) => _steps.Add(new Step(title, hint, content, counted ?? []));

    private void ShowStep(int index)
    {
        _current = Math.Clamp(index, 0, _steps.Count - 1);
        var step = _steps[_current];
        _page.Content = step.Content;
        _pageTitle.Text = step.Title;
        _pageHint.Text = step.Hint;
        for (var i = 0; i < _nav.Count; i++) _nav[i].Button.Classes.Set("selected", i == _current);
        _back.IsVisible = _current > 0;
        _next.IsVisible = _current < _steps.Count - 1;
        _scroll.Offset = default;
    }

    /// <summary>Soldaki sırada yanıtlanan madde sayısı; açılıp kapanan kutular.</summary>
    private void Refresh()
    {
        foreach (var sync in _sync) sync();
        for (var i = 0; i < _steps.Count; i++)
        {
            var keys = _steps[i].Counted;
            if (keys.Length == 0) continue;
            var filled = keys.Count(k => _fields[k].Get().Trim().Length > 0);
            _nav[i].Count.Text = filled == keys.Length ? "Hepsi dolu" : $"{filled} / {keys.Length} dolu";
        }
    }

    // ---- Alanlar ----

    private TextBox Text(string key, double width = double.NaN)
    {
        var box = new TextBox { MaxLength = 500, Width = width };
        box.TextChanged += (_, _) => { if (!_loading) Refresh(); };
        _fields[key] = (() => box.Text ?? "", value => box.Text = value);
        return box;
    }

    /// <summary>İki seçenekli düğme çifti (Hayır/Evet, Var/Yok). Seçili olana yeniden basınca boşalır.</summary>
    /// <summary>Seçeneklerden biri seçilir (Var/Yok, muayene türü); seçileni yeniden basmak boşaltır.</summary>
    private Control Choice(string key, params string[] options)
    {
        var buttons = options.Select(o => new ToggleButton { Content = o, MinWidth = 64, Padding = new Thickness(12, 4), HorizontalContentAlignment = HorizontalAlignment.Center }).ToArray();
        foreach (var button in buttons)
            button.Click += (_, _) =>
            {
                if (button.IsChecked == true) foreach (var other in buttons.Where(b => b != button)) other.IsChecked = false;
                Refresh();
            };
        _fields[key] = (() => buttons.FirstOrDefault(b => b.IsChecked == true)?.Content as string ?? "", value => { foreach (var b in buttons) b.IsChecked = (string)b.Content! == value; });
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        panel.Children.AddRange(buttons);
        return panel;
    }

    /// <summary>Çalışma koşulları: her satırda en çok biri seçilir, listede olmayan alta yazılır. Dokunulmayan eski yazı harfi harfine kalır.</summary>
    private Control Conditions()
    {
        var other = new TextBox { MaxLength = 200, PlaceholderText = "Listede olmayan bir koşul varsa yazın" };
        other.TextChanged += (_, _) => { if (!_loading) Refresh(); };
        var rows = new StackPanel();
        var groups = new List<ToggleButton[]>();
        foreach (var (title, options) in WorkConditions.Groups)
        {
            var buttons = options.Select(o => new ToggleButton { Content = o.Label, Tag = o.Text, MinWidth = 104, Padding = new Thickness(12, 4), HorizontalContentAlignment = HorizontalAlignment.Center }).ToArray();
            foreach (var button in buttons)
                button.Click += (_, _) =>
                {
                    if (button.IsChecked == true) foreach (var b in buttons.Where(b => b != button)) b.IsChecked = false;
                    Refresh();
                };
            groups.Add(buttons);
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            line.Children.AddRange(buttons);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*") };
            row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(At(line, 1));
            rows.Children.Add(new Border { BorderBrush = Faint, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 6), Child = row });
        }
        string Now() => WorkConditions.Join(groups.Select(g => g.FirstOrDefault(b => b.IsChecked == true)?.Tag as string ?? ""), other.Text ?? "");
        string saved = "", shown = "";
        _fields[Ek2.Conditions] = (() => Now() is var now && now == shown ? saved : now, value =>
        {
            var (chosen, rest) = WorkConditions.Read(value);
            for (var i = 0; i < groups.Count; i++) foreach (var b in groups[i]) b.IsChecked = (string)b.Tag! == chosen[i];
            // Aktarılan formdaki uzun yazı kesilmesin.
            other.MaxLength = Math.Max(200, rest.Length);
            other.Text = rest;
            (saved, shown) = (value, Now());
        });
        return Stack(rows, Labeled("Diğer", other));
    }

    /// <summary>Hayır/Evet sorusu; açıklama kutusu yalnız Evet seçilince (ya da içi doluysa) görünür.</summary>
    private Control Ask(FormField f)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(new TextBlock { Text = Plain(f.Label), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        row.Children.Add(At(Choice(f.Key, Ek2.No, Ek2.Yes), 1, new Thickness(12, 0, 0, 0)));
        var note = Text(f.NoteKey);
        note.PlaceholderText = "Açıklama";
        note.Margin = new Thickness(0, 6, 0, 0);
        _sync.Add(() => note.IsVisible = _fields[f.Key].Get() == Ek2.Yes || note.Text is { Length: > 0 });
        return new Border
        {
            BorderBrush = Faint, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 6),
            Child = new StackPanel { Children = { row, note } },
        };
    }

    /// <summary>Sigara/alkol: Hayır'da bıraktıysa, Evet'te içiyorsa ne kadar (kâğıttaki noktalı yerler).</summary>
    private Control Habit(string key, FormField[] quit, FormField[] now)
    {
        Control Line(string title, FormField[] fields)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(24, 6, 0, 2) };
            line.Children.Add(new TextBlock { Text = title, Width = 84, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold });
            foreach (var f in fields)
            {
                line.Children.Add(Text(f.Key, 76));
                line.Children.Add(new TextBlock { Text = f.Label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
            }
            return line;
        }
        var quitLine = Line("Bıraktıysa:", quit);
        var nowLine = Line("İçiyor:", now);
        bool Any(FormField[] fields) => fields.Any(x => _fields[x.Key].Get().Trim().Length > 0);
        _sync.Add(() =>
        {
            quitLine.IsVisible = _fields[key].Get() == Ek2.No || Any(quit);
            nowLine.IsVisible = _fields[key].Get() == Ek2.Yes || Any(now);
        });
        return new Border
        {
            BorderBrush = Faint, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 8),
            Child = new StackPanel { Children = { quitLine, nowLine } },
        };
    }

    private Button FillButton(string text, IEnumerable<string> keys, string value)
    {
        var button = new Button { Content = text, Classes = { "secondary" }, Padding = new Thickness(12, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
        button.Click += (_, _) =>
        {
            foreach (var key in keys)
                if (_fields[key].Get().Trim().Length == 0) _fields[key].Set(value);
            Refresh();
        };
        return button;
    }

    /// <summary>
    /// Önceki muayeneden gelebilecek alanlar: anamnez, fizik muayene, boy, laboratuvar. Grubun ilk anahtarı yanıt, kalanlar açıklamaları.
    /// Tansiyon, nabız ve kilo yok: her muayenede ölçülür.
    /// </summary>
    private static readonly string[][] FromPrevious =
    [
        .. Ek2.Answers.Select(f => (string[])[f.Key, f.NoteKey, .. (f.Key switch
        {
            Ek2.Smoking => [.. Ek2.SmokingQuit, .. Ek2.SmokingNow],
            Ek2.Alcohol => [.. Ek2.AlcoholQuit, .. Ek2.AlcoholNow],
            _ => Array.Empty<FormField>(),
        }).Select(x => x.Key)]),
        .. Ek2.Physical.Concat(Ek2.Lab).Select(f => f.Key).Append(Ek2.Height).Select(k => new[] { k }),
    ];

    /// <summary>Açık formun tarihinden önceki, içinde muayene bilgisi olan son form.</summary>
    private MedicalForm? PreviousForm()
    {
        var date = _date.SelectedDate.ToDate() ?? _service.Today;
        return _savedForms.FirstOrDefault(f => f.Id != _form.Id && f.Date < date && FromPrevious.Any(g => f[g[0]].Trim().Length > 0));
    }

    /// <summary>Boş alanları önceki muayeneden doldurur; yazılmış olanı ezmez. Açıklama yalnız yanıt da aynıysa gelir.</summary>
    private void Previous_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (PreviousForm() is not { } previous) return;
        var count = 0;
        foreach (var group in FromPrevious)
        {
            var answer = previous[group[0]].Trim();
            var now = _fields[group[0]].Get().Trim();
            if (answer.Length == 0 || now.Length > 0 && now != answer) continue;
            foreach (var key in group)
            {
                var value = previous[key].Trim();
                if (value.Length == 0 || _fields[key].Get().Trim().Length > 0) continue;
                _fields[key].Set(value);
                count++;
            }
        }
        Refresh();
        Say(count == 0 ? "Doldurulacak boş alan yok." : $"{ExamCell.Text(previous.Date)} muayenesinden {count} alan dolduruldu. Tansiyon, nabız ve kiloyu yazın.");
    }
    private Control FirstExamRow(FirstExam exam)
    {
        var picker = new CalendarDatePicker { Width = 170, SelectedDate = exam.Date, DisplayDateEnd = _service.Today.ToDateTime(TimeOnly.MinValue) };
        picker.SelectedDateChanged += (_, _) => exam.Date = picker.SelectedDate;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("200,Auto"), IsVisible = exam.IsVisible };
        row.Children.Add(new TextBlock { Text = exam.Label, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(At(picker, 1));
        exam.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FirstExam.IsVisible)) row.IsVisible = exam.IsVisible;
            if (e.PropertyName == nameof(FirstExam.Date) && picker.SelectedDate != exam.Date) picker.SelectedDate = exam.Date;
        };
        return row;
    }

    private static Control Stack(params Control[] items)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.AddRange(items);
        return panel;
    }

    private static TextBlock SubHeading(string text, bool top = true) => new()
    {
        Text = text, FontWeight = FontWeight.SemiBold, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top ? 12 : 0, 0, 2),
    };

    private static Grid Columns(int count, IEnumerable<Control> items)
    {
        var grid = new Grid();
        for (var i = 0; i < count; i++)
        {
            if (i > 0) grid.ColumnDefinitions.Add(new ColumnDefinition(14, GridUnitType.Pixel));
            grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        }
        var index = 0;
        foreach (var item in items)
        {
            if (index % count == 0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            item.Margin = new Thickness(0, 0, 0, 10);
            Grid.SetRow(item, index / count);
            Grid.SetColumn(item, index % count * 2);
            grid.Children.Add(item);
            index++;
        }
        return grid;
    }

    private static Control Labeled(string label, Control control) => new StackPanel
    {
        Children = { new TextBlock { Text = label, Classes = { "label" } }, control },
    };

    private static Control Sentence(string number, Control box, string rest) => new StackPanel
    {
        Orientation = Orientation.Horizontal, Spacing = 10,
        Children =
        {
            new TextBlock { Text = number, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, box,
            new TextBlock { Text = rest, VerticalAlignment = VerticalAlignment.Center },
        },
    };

    // ---- Vesikalık ----

    private Control PhotoBlock()
    {
        var choose = new Button { Content = "Fotoğraf seç", Classes = { "secondary" } };
        choose.Click += Photo_Click;
        _photoRemove.Click += (_, _) => UsePhoto(null);
        var empty = new TextBlock
        {
            Text = "Fotoğraf\nyok", Classes = { "soft" }, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var frame = new Border
        {
            Width = 105, Height = 135, BorderBrush = Line, BorderThickness = new Thickness(1), Background = Ground, CornerRadius = new CornerRadius(4),
            ClipToBounds = true, Child = new Panel { Children = { empty, _photoImage } },
        };
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,18,*"),
            Children =
            {
                frame,
                At(new StackPanel
                {
                    Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        Soft("PDF'te formun sağ üstündeki fotoğraf yerine basılır. Telefonla çekilmiş ya da taranmış fotoğraf olur; program vesikalık boyunda kırpar."),
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { choose, _photoRemove } },
                    },
                }, 2),
            },
        };
    }

    /// <summary>Vesikalığı kutuda gösterir; kaydedilince karta yazılır. Boşsa kaldırır.</summary>
    public void UsePhoto(byte[]? image)
    {
        _photo = image;
        _photoImage.Source = image is null ? null : new Bitmap(new MemoryStream(image));
        _photoImage.IsVisible = _photoRemove.IsVisible = image is not null;
    }

    private async void Photo_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Vesikalık fotoğrafı seçin",
            AllowMultiple = false,
            SuggestedStartLocation = await StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Pictures),
            FileTypeFilter = [new FilePickerFileType("Fotoğraf") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.bmp", "*.webp"] }],
        });
        if (files.Count == 0) return;
        try
        {
            await using var stream = await files[0].OpenReadAsync();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            copy.Position = 0;
            UsePhoto(PhotoMaker.Prepare(copy));
            Say("Fotoğraf konuldu; kaydedince karta yazılır.");
        }
        catch (UserException ex) { Fail(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Fail($"Fotoğraf açılamadı: {ex.Message}"); }
    }

    private static TextBlock Soft(string text) => new() { Text = text, Classes = { "soft" } };
    private static string Plain(string label) => label.StartsWith("- ", StringComparison.Ordinal) ? label[2..] : label;

    private static T At<T>(T control, int column, Thickness? margin = null) where T : Control
    {
        Grid.SetColumn(control, column);
        if (margin is { } m) control.Margin = m;
        return control;
    }

    private static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    // ---- Form ----

    private void ShowHeader()
    {
        var e = _card.Saved;
        Title = _card.IsNew ? "Yeni çalışan" : $"{e.FullName}: muayene formu";
        _title.Text = _card.IsNew ? "Yeni çalışan" : e.FullName;
        _subtitle.Text = _card.IsNew ? "İşe giriş muayene formu (EK-2). Adımları sırayla doldurun; istediğiniz an kaydedebilirsiniz."
            : $"Muayene formu (EK-2) · {e.DepartmentName}, {Labels.Of(e.Collar).ToLower(TurkishText.Culture)}{(e.Active ? "" : " · işten ayrıldı")}";
        _formPicker.IsVisible = !_card.IsNew;
        _active.IsVisible = _card.CanAddExam;
        _active.Content = _card.ActiveText;
    }

    private void ShowList(IReadOnlyList<MedicalForm> saved, MedicalForm open)
    {
        _loading = true;
        _savedForms = saved;
        var items = saved.Select(f => new Choice<MedicalForm>(f, $"{ExamCell.Text(f.Date)} formu · {f.By}")).ToList();
        if (open.Id == 0) items.Insert(0, new Choice<MedicalForm>(open, "Yeni form (kaydedilmedi)"));
        _forms.ItemsSource = items;
        _forms.SelectedItem = items.First(c => c.Value.Id == open.Id);
        _loading = false;
        Load(open);
    }

    private void Load(MedicalForm form)
    {
        _loading = true;
        _form = form;
        foreach (var (key, field) in _fields) field.Set(form[key]);
        _doctor.Text = form[Ek2.Doctor];
        _date.SelectedDate = form.Date.ToDateTime(TimeOnly.MinValue);
        _bmiOf = (form[Ek2.Height], form[Ek2.Weight]);
        _autoFitFor = form[Ek2.FitFor];
        // Kartın "Yapıldı" kutuları formun tarihine göre: o gün kayıtlı olan işaretli ve kilitli.
        _card.ExamNote = "Muayene formu";
        _card.ExamDate = form.Date;
        _remove.IsVisible = form.Id != 0;
        _error.Text = "";
        _loading = false;
        ShowHeader();
        Refresh();
    }

    /// <summary>Bölüm seçilince sonuç cümlesindeki iş de o olur (elle yazılmadıysa).</summary>
    private void Card_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(EmployeeViewModel.Department) || _card.Department is not { } department) return;
        var name = department.Value.Name.ToUpper(TurkishText.Culture);
        var fitFor = _fields[Ek2.FitFor];
        if (fitFor.Get().Trim().Length == 0 || fitFor.Get() == _autoFitFor) fitFor.Set(name);
        _autoFitFor = name;
    }

    private MedicalForm Collect()
    {
        var values = _fields.ToDictionary(x => x.Key, x => x.Value.Get().Trim());
        values[Ek2.Doctor] = (_doctor.Text ?? "").Trim();
        return _form with { Date = _date.SelectedDate.ToDate() ?? _service.Today, Values = values };
    }

    private bool FormDirty
    {
        get
        {
            var now = Collect();
            return now.Date != _form.Date || Ek2.Keys.Any(key => now[key] != _form[key].Trim());
        }
    }

    private bool PhotoDirty => !(_photo ?? []).AsSpan().SequenceEqual(_photoSaved ?? []);

    private bool IsDirty => _card.IsDirty || FormDirty || PhotoDirty;

    /// <summary>Önce çalışan kartı (yeniyse eklenir), sonra form kaydedilir. Kartta "Yapıldı" işaretlenen kontroller formun tarihiyle takibe girer.</summary>
    private bool Save()
    {
        var form = Collect();
        // Form kaydının kuralları: kart kaydedildikten sonra form reddedilmesin (yeni çalışan eklenip formu kalmasın).
        if (form.Date > _service.Today || form.Date.Year < 1970)
        {
            Fail(form.Date > _service.Today ? "Muayene tarihi bugünden ileri olamaz." : "Muayene tarihini denetleyin.");
            ShowStep(_steps.Count - 1);
            return false;
        }
        var added = form.Id == 0;
        var created = _card.IsNew;
        var also = "";
        if (created || _card.IsDirty)
        {
            if (!_card.Save())
            {
                Fail(_card.Error);
                ShowStep(0);
                return false;
            }
            also = _card.ExamsAdded;
            Changed = true;
        }
        try
        {
            if (PhotoDirty)
            {
                _service.SetPhoto(_card.Id, _photo);
                _photoSaved = _photo;
            }
            var id = _service.SaveForm(form with { EmployeeId = _card.Id });
            Changed = true;
            var message = created ? $"{_card.Saved.FullName} eklendi{also}." : $"{ExamCell.Text(form.Date)} tarihli form {(added ? "eklendi" : "kaydedildi")}{also}.";
            var saved = _service.GetForms(_card.Id);
            ShowList(saved, saved.First(f => f.Id == id));
            Say(message);
            return true;
        }
        catch (UserException e)
        {
            Fail(e.Message);
            return false;
        }
    }

    private void Say(string message)
    {
        _message.Text = Message = message;
        _error.Text = "";
    }

    private void Fail(string error)
    {
        _message.Text = "";
        _error.Text = error;
    }

    private async void Forms_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || _forms.SelectedItem is not Choice<MedicalForm> chosen || chosen.Value == _form) return;
        if (!await LeaveForm("Başka bir forma"))
        {
            _loading = true;
            _forms.SelectedItem = ((IEnumerable<Choice<MedicalForm>>)_forms.ItemsSource!).First(c => c.Value == _form);
            _loading = false;
            return;
        }
        Load(chosen.Value);
        _message.Text = "";
    }

    private async void New_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!await LeaveForm("Yeni forma")) return;
        try
        {
            ShowList(_service.GetForms(_card.Id), _service.NewForm(_card.Id));
            ShowStep(0);
            Say("Yeni form açıldı. Adımları doldurup Kaydet'e basın.");
        }
        catch (UserException ex) { Fail(ex.Message); }
    }

    /// <summary>Formdaki yazılanlar ve kartta işaretlenen "Yapıldı"lar kaydedilmediyse sorar; geçilecekse işaretler kalkar.</summary>
    private async Task<bool> LeaveForm(string where)
    {
        var ticks = _card.HasTicks;
        if (!FormDirty && !ticks) return true;
        var lost = FormDirty && ticks ? "bu formda yazdıklarınız ve \"Yapıldı\" işaretleri" : ticks ? "\"Yapıldı\" işaretleri" : "bu formda yazdıklarınız";
        if (!await MessageWindow.Ask(this, "Değişiklikler kaydedilmedi", $"{where} geçerseniz {lost} silinir.", "Kaydetmeden geç")) return false;
        _card.ClearTicks();
        return true;
    }

    private async void Remove_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!await MessageWindow.Ask(this, "Form kaldırılsın mı?", $"{ExamCell.Text(_form.Date)} tarihli form listeden çıkar. Muayene kontrolü kaydı yerinde kalır.", "Kaldır")) return;
        try
        {
            var date = _form.Date;
            _service.RemoveForm(_form.Id);
            Changed = true;
            var saved = _service.GetForms(_card.Id);
            ShowList(saved, saved.FirstOrDefault() ?? _service.NewForm(_card.Id));
            Say($"{ExamCell.Text(date)} tarihli form kaldırıldı.");
        }
        catch (UserException ex) { Fail(ex.Message); }
    }

    /// <summary>Çalışan kartındaki gibi: işten ayrıldı olarak işaretler ya da işe geri alır, sonra pencere kapanır.</summary>
    private async void Active_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var leaving = _card.IsActive;
        if (leaving && !await MessageWindow.Ask(this, $"{_card.Title} işten ayrıldı mı?", "Takip listesinden çıkar; formları ve geçmişi silinmez. Aynı yerden işe geri alabilirsiniz.", "Ayrıldı olarak işaretle")) return;
        if (IsDirty)
        {
            if (!await MessageWindow.Ask(this, "Değişiklikler kaydedilmedi", "Yazdıklarınız önce kaydedilsin mi?", "Kaydet ve devam et")) return;
            if (!Save()) return;
        }
        try
        {
            _service.SetEmployeeActive(_card.Id, !leaving);
            Changed = true;
            Say($"{_card.Title} {(leaving ? "işten ayrıldı olarak işaretlendi" : "işe geri alındı")}.");
            _closeAnyway = true;
            Close();
        }
        catch (UserException ex) { Fail(ex.Message); }
    }

    /// <summary>Açık form (kaydedilmemişse önce kaydedilir) ya da özeti, vesikalığıyla PDF olarak açılır.</summary>
    private async Task OpenPdf(bool summary)
    {
        if ((_form.Id == 0 || IsDirty) && !Save()) return;
        _pdf.IsEnabled = _summary.IsEnabled = _save.IsEnabled = false;
        Say("PDF hazırlanıyor…");
        try
        {
            await PersonPdf.OpenAsync(_form, _photoSaved, summary);
            Say(summary ? "Özet PDF olarak açıldı." : "Form PDF olarak açıldı.");
        }
        catch (UserException ex) { Fail(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Fail($"PDF açılamadı: {ex.Message}"); }
        finally { _pdf.IsEnabled = _summary.IsEnabled = _save.IsEnabled = true; }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && !e.Handled) Close();
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeAnyway || !IsDirty) return;
        e.Cancel = true;
        if (!await MessageWindow.Ask(this, "Değişiklikler kaydedilmedi", "Kaydetmeden kapatırsanız yazdıklarınız silinir.", "Kaydetmeden kapat")) return;
        _closeAnyway = true;
        Close();
    }
}
