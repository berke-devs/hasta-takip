using Avalonia.Controls;
using Avalonia.Interactivity;
using HastaTakip.Core;
using HastaTakip.Core.Import;

namespace HastaTakip.Desktop.Views;

/// <summary>İSG programı dosyasından ne ekleneceğini gösterir; düğmeye basılınca 20'şer kişilik parçalarla yazar (ilk parçadan önce yedek alınır).</summary>
public partial class IsgWindow : Window
{
    private const int Batch = 20;
    private readonly IHealthService _service = null!;
    private readonly IReadOnlyList<IsgPerson> _people = [];

    public IsgWindow() => InitializeComponent();

    public IsgWindow(IHealthService service, IReadOnlyList<IsgPerson> people, string fileName) : this()
    {
        _service = service;
        _people = people;
        var p = service.PreviewIsg([.. people.Select(x => x.Key)]);
        var missing = p.People - p.Matched;
        SummaryText.Text = $"{p.Matched} çalışana {p.Forms} muayene formu, {p.Exams} muayene kaydı ve {p.Photos} vesikalık eklenecek";
        var details = new List<string>();
        if (p.NationalIds > 0) details.Add($"{p.NationalIds} kişinin boş kimlik no'su doldurulacak");
        if (p.Later > 0) details.Add($"{p.Later} kişinin son muayene tarihi ilerleyecek");
        if (missing > 0) details.Add($"{missing} kişi programda bulunamadı, aktarılmayacak");
        DetailText.Text = string.Join(" · ", details);
        DetailText.IsVisible = details.Count > 0;
        FileText.Text = $"{fileName} · dosyada {p.People} kişi. Dolu bilgilere dokunulmaz: aynı günün formu ya da muayene kaydı, var olan vesikalık ve kimlik no olduğu gibi kalır. Aktarmadan önce kendiliğinden yedek alınır.";
        RemarksTitle.Text = p.Remarks.Count == 0 ? "Herkes kimlik no'sundan bulundu; denetlenecek kişi yok." : "Denetlenecek kişiler:";
        RemarksList.ItemsSource = p.Remarks.OrderByDescending(r => r.Left).ThenBy(r => r.Row).ToList();
        RemarksList.IsVisible = p.Remarks.Count > 0;
        var anything = p.Forms + p.Exams + p.Photos + p.NationalIds > 0;
        ImportButton.Content = anything ? $"{p.Matched} çalışana aktar" : "Eklenecek bir şey yok";
        ImportButton.IsEnabled = anything;
    }

    /// <summary>Vazgeçildiyse boş.</summary>
    public IsgResult? Result { get; private set; }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private bool _importing;

    /// <summary>Aktarma sürerken pencere kapanmaz: iş görünmeden sürmesin, sonucu kaybolmasın.</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_importing) e.Cancel = true;
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        ImportButton.IsEnabled = CancelButton.IsEnabled = false;
        ErrorText.IsVisible = false;
        _importing = true;
        var total = new IsgResult(0, 0, 0, 0, 0, 0);
        var sent = 0;
        try
        {
            foreach (var part in _people.Chunk(Batch))
            {
                ProgressText.Text = $"Aktarılıyor: {sent} / {_people.Count} kişi";
                var first = sent == 0;
                var r = await Task.Run(() => _service.ImportIsg(part, first));
                total = new IsgResult(total.People + r.People, total.Forms + r.Forms, total.Exams + r.Exams, total.Photos + r.Photos,
                    total.NationalIds + r.NationalIds, total.NotFound + r.NotFound);
                sent += part.Length;
            }
            Result = total;
            _importing = false;
            Close();
        }
        catch (UserException error)
        {
            _importing = false;
            // Yazılan parçalar kalır; dosya yeniden aktarılınca yalnız eksikler eklenir.
            Result = sent > 0 ? total : null;
            ProgressText.Text = sent > 0 ? $"{sent} / {_people.Count} kişi aktarıldı" : "";
            ErrorText.Text = error.Message + (sent > 0 ? " Aynı dosyayı yeniden aktarırsanız kalanlar eklenir." : "");
            ErrorText.IsVisible = true;
            CancelButton.IsEnabled = true;
            CancelButton.Content = "Kapat";
        }
        finally
        {
            _importing = false;
            CancelButton.IsEnabled = true;
        }
    }
}
