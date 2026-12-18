using Avalonia.Controls;
using Avalonia.Interactivity;
using HastaTakip.Core;
using HastaTakip.Core.Import;

namespace HastaTakip.Desktop.Views;

/// <summary>Tablodan ne aktarılacağını ve denetlenecek satırları gösterir; yalnız düğmeye basılınca yazar.</summary>
public partial class ImportWindow : Window
{
    private readonly IHealthService _service = null!;
    private readonly ImportPlan _plan = null!;

    public ImportWindow() => InitializeComponent();

    public ImportWindow(IHealthService service, ImportPlan plan, string fileName) : this()
    {
        _service = service;
        _plan = plan;
        var left = plan.Remarks.Count(r => r.Left);
        SummaryText.Text = $"{plan.People.Count} çalışan ve {plan.People.Sum(p => p.Exams.Count)} kontrol aktarılacak";
        FileText.Text = fileName + (left > 0 ? $" · {left} satır aktarılmayacak" : "");
        RemarksTitle.Text = plan.Remarks.Count == 0 ? "Denetlenecek satır yok." : "Denetlenecek satırlar. Aktardıktan sonra kişinin kartından da düzeltebilirsiniz.";
        RemarksList.ItemsSource = plan.Remarks;
        RemarksList.IsVisible = plan.Remarks.Count > 0;
        ImportButton.Content = $"{plan.People.Count} çalışanı aktar";
        ImportButton.IsEnabled = plan.People.Count > 0;
    }

    /// <summary>Vazgeçildiyse boş.</summary>
    public ImportResult? Result { get; private set; }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Import_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Result = _service.ImportEmployees(_plan.People);
            Close();
        }
        catch (UserException error)
        {
            ErrorText.Text = error.Message;
            ErrorText.IsVisible = true;
        }
    }
}
