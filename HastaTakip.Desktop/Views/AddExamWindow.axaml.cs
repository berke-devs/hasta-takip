using Avalonia.Controls;
using Avalonia.Interactivity;
using HastaTakip.Core;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

/// <summary>Bir ya da birden çok çalışana aynı günün kontrollerini ekler (röntgen aracının geldiği gün gibi).</summary>
public partial class AddExamWindow : Window
{
    private readonly IHealthService _service = null!;
    private readonly IReadOnlyList<Employee> _people = [];

    public AddExamWindow() => InitializeComponent();

    public AddExamWindow(IHealthService service, IReadOnlyList<Employee> people) : this()
    {
        _service = service;
        _people = people;
        PeopleText.Text = people.Count == 1 ? people[0].FullName : $"{people.Count} kişi: {string.Join(", ", people.Select(p => p.FullName))}";
        foreach (var type in Labels.ExamTypes)
        {
            // Yüksekte çalışma yalnız yüksekte çalışanlara eklenir.
            if (type == ExamType.WorkAtHeight && !people.Any(p => p.WorksAtHeight)) continue;
            var some = type == ExamType.WorkAtHeight && !people.All(p => p.WorksAtHeight);
            TypesPanel.Children.Add(new CheckBox { Content = Labels.Of(type) + (some ? " (yalnız yüksekte çalışanlara)" : ""), Tag = type });
        }
        // İşe giriş burada yok: yeni gireni kartın "Yeni giren" işareti gösterir.
        ReasonBox.ItemsSource = new[] { Labels.Periodic }.Concat(Labels.ExamReasons).ToList();
        ReasonBox.SelectedIndex = 0;
        DateBox.SelectedDate = service.Today.ToDateTime(TimeOnly.MinValue);
        DateBox.DisplayDateEnd = DateBox.SelectedDate;
        ShowKind();
    }

    private bool Requesting => DoneChoice.IsChecked != true;
    private string Reason => ReasonBox.SelectedItem as string ?? "";

    private void Reason_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (SaveButton is not null) ShowKind();
    }

    private void Kind_Changed(object? sender, RoutedEventArgs e)
    {
        if (SaveButton is not null) ShowKind(); // pencere kurulurken de çağrılır
    }

    private void ShowKind()
    {
        DonePanel.IsVisible = NextPanel.IsVisible = NotePanel.IsVisible = !Requesting;
        DateLabel.Text = Requesting ? "İstendiği tarih" : "Yapıldığı tarih";
        HintText.Text = Requesting ? "Grafi dışarıda çekilecekse seçin. Listede \"İstendi\" görünür, sonucu tarihiyle ekleyince kendiliğinden kalkar. Tarihi bilmiyorsanız boş bırakın."
            : Reason == "Diğer" ? "Nedeni not kutusuna yazın. Sonraki tarihi yalnız hekim ayrı bir tarih verdiyse yazın."
            : "Sonraki tarihi yalnız hekim ayrı bir tarih verdiyse yazın. Boşsa süreye göre hesaplanır.";
        SaveButton.Content = Requesting ? "İstendi olarak kaydet" : "Kontrolü ekle";
        ErrorText.IsVisible = false;
    }

    public bool Saved { get; private set; }
    public string Message { get; private set; } = "";

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Requesting)
            {
                var changed = _service.RequestExams(_people.Select(p => p.Id), Labels.Outside, DateBox.SelectedDate.ToDate());
                if (changed == 0) throw new UserException("Grafi zaten bu tarihle istendi görünüyor.");
                Message = changed == 1 ? "Akciğer grafisi istendi olarak kaydedildi." : $"{changed} kişinin akciğer grafisi istendi olarak kaydedildi.";
                Saved = true;
                Close();
                return;
            }

            var types = TypesPanel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (ExamType)c.Tag!).ToList();
            if (types.Count == 0) throw new UserException("Yapılan kontrolü işaretleyin.");
            var date = DateBox.SelectedDate.ToDate() ?? throw new UserException("Yapıldığı tarihi seçin.");
            var note = NoteBox.Text ?? "";
            var next = NextBox.SelectedDate.ToDate();
            if (Reason == "Diğer" && note.Trim().Length == 0) throw new UserException("Diğer seçildiyse nedenini not kutusuna yazın.");
            if (next is not null && types.Count > 1) throw new UserException("Sonraki tarih yazarken tek kontrol işaretleyin; öbürlerini ayrıca ekleyin.");

            var climbers = _people.Where(p => p.WorksAtHeight).Select(p => p.Id).ToList();
            var expected = types.Sum(t => t == ExamType.WorkAtHeight ? climbers.Count : _people.Count);
            var others = types.Where(t => t != ExamType.WorkAtHeight).ToList();
            var added = others.Count > 0 ? _service.AddExams(_people.Select(p => p.Id), others, date, note, next, Reason) : 0;
            // İlki yazıldıktan sonra ikincisi olmazsa liste yine yenilensin.
            if (added > 0) Saved = true;
            if (types.Contains(ExamType.WorkAtHeight)) added += _service.AddExams(climbers, [ExamType.WorkAtHeight], date, note, next, Reason);

            if (added == 0) throw new UserException("Bu kontroller o gün için zaten kayıtlı.");
            Message = $"{added} kontrol eklendi{(added < expected ? $", {expected - added} tanesi zaten kayıtlıydı" : "")}.";
            Saved = true;
            Close();
        }
        catch (UserException error)
        {
            ErrorText.Text = error.Message;
            ErrorText.IsVisible = true;
        }
    }
}
