using Avalonia.Controls;
using Avalonia.Interactivity;
using HastaTakip.Core;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

public partial class EmployeeWindow : Window
{
    private readonly IHealthService _service = null!;
    private bool _closeAnyway;

    public EmployeeWindow() => InitializeComponent();

    public EmployeeWindow(IHealthService service, long id) : this()
    {
        _service = service;
        DataContext = Model = new EmployeeViewModel(service, id);
    }

    public EmployeeViewModel Model { get; } = null!;

    /// <summary>Kapandığında listenin yenilenmesi gerekiyor mu?</summary>
    public bool Changed { get; private set; }
    public string Message { get; private set; } = "";

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        var added = Model.IsNew;
        if (!Model.IsDirty && !added) { Close(); return; }
        if (!Model.Save()) return;
        Done($"{Model.Title} {(added ? "eklendi" : "kaydedildi")}{Model.ExamsAdded}.");
        Close();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeAnyway || !Model.IsDirty) return;
        e.Cancel = true;
        if (!await MessageWindow.Ask(this, "Değişiklikler kaydedilmedi", "Kaydetmeden kapatırsanız yazdıklarınız silinir.", "Kaydetmeden kapat")) return;
        _closeAnyway = true;
        Close();
    }

    private async void AddExam_Click(object? sender, RoutedEventArgs e)
    {
        var window = new AddExamWindow(_service, [_service.GetEmployee(Model.Id).Employee]);
        await window.ShowDialog(this);
        if (!window.Saved) return;
        Done(window.Message);
        Model.RefreshExams();
    }

    private async void RemoveExam_Click(object? sender, RoutedEventArgs e)
    {
        var line = (HistoryLine)((Button)sender!).DataContext!;
        if (line.Record is null)
        {
            if (!await MessageWindow.Ask(this, "İstek kaldırılsın mı?", $"{line.Label} artık \"İstendi\" görünmez.", "Kaldır")) return;
            _service.CancelRequest(Model.Id, line.Type);
            Done($"{Model.Title}: {line.Label.ToLower(TurkishText.Culture)} isteği kaldırıldı.");
            Model.RefreshExams();
            return;
        }
        if (!await MessageWindow.Ask(this, "Kontrol kaldırılsın mı?", $"{line.Date} tarihli {line.Label.ToLower(TurkishText.Culture)} geçmişten çıkar. Sonraki tarih yeniden hesaplanır.", "Kaldır")) return;
        _service.RemoveExam(line.Record.Id);
        Done($"{Model.Title}: {line.Label.ToLower(TurkishText.Culture)} kaydı kaldırıldı.");
        Model.RefreshExams();
    }

    private async void Active_Click(object? sender, RoutedEventArgs e)
    {
        var leaving = Model.IsActive;
        if (leaving && !await MessageWindow.Ask(this, $"{Model.Title} işten ayrıldı mı?", "Takip listesinden çıkar, geçmişi silinmez. \"İşten ayrılanlar\" listesinden geri alabilirsiniz.", "Ayrıldı olarak işaretle")) return;
        // Kartta yazılanlar kapanırken kaybolmasın.
        if (Model.IsDirty)
        {
            if (!await MessageWindow.Ask(this, "Değişiklikler kaydedilmedi", "Karttaki değişiklikleriniz önce kaydedilsin mi?", "Kaydet ve devam et")) return;
            if (!Model.Save()) return;
        }
        _service.SetEmployeeActive(Model.Id, !leaving);
        Done($"{Model.Title} {(leaving ? "işten ayrıldı olarak işaretlendi" : "işe geri alındı")}.");
        _closeAnyway = true;
        Close();
    }

    private void Done(string message)
    {
        Changed = true;
        Message = message;
    }
}
