using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using HastaTakip.Core;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

public partial class TrackingView : UserControl
{
    public TrackingView()
    {
        InitializeComponent();
        // Açıklama sağlık bilgisidir: izleyiciye boş gelir, sütunu da görünmez.
        DataContextChanged += (_, _) => { if (DataContext is TrackingViewModel model) List.Columns[^1].IsVisible = model.CanWrite; };
        // Tablo Enter'ı kendisi alıp alt satıra geçer: kartı açmak için ondan önce yakalanır.
        List.AddHandler(KeyDownEvent, List_KeyDown, RoutingStrategies.Tunnel);
    }

    private TrackingViewModel Model => (TrackingViewModel)DataContext!;
    private MainWindow Main => (MainWindow)TopLevel.GetTopLevel(this)!;

    private void Tile_Click(object? sender, RoutedEventArgs e) => Model.Select((StateTile)((Button)sender!).DataContext!);
    private void Clear_Click(object? sender, RoutedEventArgs e) => Model.ClearFilters();

    private void List_SelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        Model.Selection = [.. List.SelectedItems.OfType<EmployeeRow>()];

    /// <summary>Yeni çalışan işe giriş muayene formuyla eklenir: kart bilgileri formun ilk sayfasındadır.</summary>
    private async void New_Click(object? sender, RoutedEventArgs e) => await OpenForm(0);
    private async void Open_Click(object? sender, RoutedEventArgs e) => await OpenCard(Model.Selection[0].Id);

    private async void List_DoubleTapped(object? sender, TappedEventArgs e)
    {
        // Başlığa çift tıklama sıralamadır, kart açmaz.
        if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<DataGridRow>(includeSelf: true)?.DataContext is EmployeeRow row) await OpenCard(row.Id);
    }

    private async void List_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Model.Selection.Count != 1) return;
        e.Handled = true;
        await OpenCard(Model.Selection[0].Id);
    }

    private async void Excel_Click(object? sender, RoutedEventArgs e) =>
        await Export("xlsx", "Excel dosyası", path => ListExcel.Write(path, Model.VisibleRows, Model.Today, Model.CanWrite));

    private async void Pdf_Click(object? sender, RoutedEventArgs e) =>
        await Export("pdf", "PDF belgesi", path => PdfMaker.CreateAsync(ListPdf.Render(Model.VisibleRows, Model.FilterText, Model.Today, Model.CanWrite), path));

    /// <summary>Listede görünenlerin hepsi (süzgeç yoksa bütün çalışanlar) ekrandaki sırayla aktarılır; dosya kaydedilince açılır.</summary>
    private async Task Export(string extension, string kind, Func<string, Task> write)
    {
        if (Model.VisibleRows.Count == 0) { Model.Message = "Listede kimse yok."; return; }
        var file = await Main.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"{kind} nereye kaydedilsin?",
            SuggestedFileName = $"Periyodik kontrol listesi {Model.Today:yyyy-MM-dd}.{extension}",
            SuggestedStartLocation = await Main.StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Desktop),
            DefaultExtension = extension,
            FileTypeChoices = [new FilePickerFileType(kind) { Patterns = [$"*.{extension}"] }],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            Model.Message = "Aktarılıyor…";
            await write(path);
            PdfMaker.Open(path);
            Model.Message = $"{Model.VisibleRows.Count} kişi aktarıldı: {Path.GetFileName(path)}";
        }
        catch (UserException ex) { Model.Message = ex.Message; }
        catch (IOException ex) { Model.Message = $"Dosya yazılamadı: {ex.Message}"; }
    }

    private async Task OpenCard(long id)
    {
        var window = new EmployeeWindow(Main.Service, id);
        await window.ShowDialog(Main);
        if (window.Changed) Refresh([window.Model.Id], window.Message);
    }

    private async Task OpenForm(long id)
    {
        var window = new MedicalFormWindow(Main.Service, id);
        await window.ShowDialog(Main);
        if (window.Changed) Refresh([window.EmployeeId], window.Message);
    }

    private async void Appointment_Click(object? sender, RoutedEventArgs e)
    {
        if (Model.Selection is not [var row]) return;
        var window = new AppointmentWindow(Main.Service, new Appointment { EmployeeId = row.Id, Name = row.Employee.FullName, Department = row.Employee.DepartmentName });
        await window.ShowDialog(Main);
        if (window.Saved) Model.Message = $"{row.Employee.FullName}: {window.Message}";
    }

    private async void AddExam_Click(object? sender, RoutedEventArgs e)
    {
        var people = Model.Selection.Select(r => r.Employee).ToList();
        var window = new AddExamWindow(Main.Service, people);
        await window.ShowDialog(Main);
        if (window.Saved) Refresh([.. people.Select(p => p.Id)], window.Message);
    }

    /// <summary>Başkasının değişikliği: seçim ve süzgeçler yerinde kalır, liste kaymaz.</summary>
    public void RefreshInPlace() => Refresh([.. Model.Selection.Select(r => r.Id)], Model.Message, scroll: false);

    private void Refresh(IReadOnlyList<long> selected, string message, bool scroll = true)
    {
        Model.Reload();
        Model.Message = message;
        List.SelectedItems.Clear();
        foreach (var row in Model.View.Cast<EmployeeRow>().Where(r => selected.Contains(r.Id)).ToList()) List.SelectedItems.Add(row);
        if (scroll && List.SelectedItem is { } first) List.ScrollIntoView(first, null);
    }
}
