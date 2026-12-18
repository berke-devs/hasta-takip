using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using HastaTakip.Core;
using HastaTakip.Core.Import;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private SettingsViewModel Model => (SettingsViewModel)DataContext!;
    private MainWindow Main => (MainWindow)TopLevel.GetTopLevel(this)!;

    private void SaveRules_Click(object? sender, RoutedEventArgs e) => Model.SaveRules();

    private void SaveReminder_Click(object? sender, RoutedEventArgs e) => Model.Reminder.Save();
    private async void TestMail_Click(object? sender, RoutedEventArgs e) => await Model.Reminder.SendTest();
    private void ShowNotice_Click(object? sender, RoutedEventArgs e)
    {
        var main = Main;
        var lines = main.Service.GetNotice().Lines;
        new NoticeWindow("Muayene hatırlatması", lines.Count > 0 ? lines : ["Bugün geciken ya da yaklaşan yok; böyle günlerde bildirim çıkmaz."], "",
            lines.Count > 0 ? () => { if (main.Model.MayLeavePage) main.Model.ShowOverdue(); main.Activate(); } : null).Show();
    }

    private async void NewDepartment_Click(object? sender, RoutedEventArgs e) => await Edit(new DepartmentWindow(Main.Service, null));
    private async void EditDepartment_Click(object? sender, RoutedEventArgs e) =>
        await Edit(new DepartmentWindow(Main.Service, ((DepartmentRow)((Button)sender!).DataContext!).Department));
    private async void Department_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RowOf<DepartmentRow>(e) is { } row) await Edit(new DepartmentWindow(Main.Service, row.Department));
    }

    private async Task Edit(FormWindow window)
    {
        await window.ShowDialog(Main);
        if (window.Saved) Model.Reload();
    }

    private async void Backup_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await Main.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Yedeğin yazılacağı klasör" });
        if (folders.Count == 1 && folders[0].TryGetLocalPath() is { } path) Model.Backup(path);
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        var main = Main;
        var files = await main.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Periyodik muayene tablosu", FileTypeFilter = [new FilePickerFileType("Excel dosyası") { Patterns = ["*.xlsx"] }],
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path) await Import(path);
    }

    public async Task Import(string path)
    {
        var main = Main;
        ImportMessage.Text = "";
        var window = new ImportWindow(main.Service, EmployeeSheet.Read(path, main.Service.Rules, main.Service.Today), Path.GetFileName(path));
        await window.ShowDialog(main);
        if (window.Result is not { } result) return;
        ImportMessage.Text = $"{result.People} çalışan ve {result.Exams} kontrol aktarıldı."
            + (result.Departments > 0 ? $" {result.Departments} yeni bölüm açıldı." : "") + (result.Skipped.Count > 0 ? $" {result.Skipped.Count} kişi zaten kayıtlıydı." : "");
        Model.Reload();
    }

    private async void Isg_Click(object? sender, RoutedEventArgs e)
    {
        var files = await Main.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "İSG programı aktarma dosyası", FileTypeFilter = [new FilePickerFileType("Aktarma dosyası") { Patterns = ["*.json"] }],
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path) await ImportIsg(path);
    }

    public async Task ImportIsg(string path)
    {
        var main = Main;
        IsgMessage.Text = "";
        IsgWindow window;
        try { window = new IsgWindow(main.Service, IsgFile.Read(path), Path.GetFileName(path)); }
        catch (UserException error)
        {
            IsgMessage.Text = error.Message;
            return;
        }
        await window.ShowDialog(main);
        if (window.Result is not { } r) return;
        var parts = new List<string> { $"{r.Forms} muayene formu", $"{r.Exams} muayene kaydı", $"{r.Photos} vesikalık" };
        if (r.NationalIds > 0) parts.Add($"{r.NationalIds} kimlik no");
        IsgMessage.Text = $"{r.People} çalışana eklendi: {string.Join(", ", parts)}." + (r.NotFound > 0 ? $" {r.NotFound} kişi programda bulunamadı." : "");
        Model.Reload();
    }

    /// <summary>Çift tıklanan satır; tıklanan yer başlık ya da "Düzenle" düğmesiyse yok.</summary>
    private static T? RowOf<T>(TappedEventArgs e) where T : class
    {
        var visual = e.Source as Avalonia.Visual;
        if (visual?.FindAncestorOfType<Button>(includeSelf: true) is not null) return null;
        return visual?.FindAncestorOfType<DataGridRow>(includeSelf: true)?.DataContext as T;
    }
}
