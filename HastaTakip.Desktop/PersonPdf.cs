using HastaTakip.Core;

namespace HastaTakip.Desktop;

/// <summary>
/// Muayene formu penceresinde açık formun EK-2'si ya da özeti; vesikalığı varsa sağ üstteki yerine konur.
/// </summary>
public static class PersonPdf
{
    /// <summary>Açılan PDF'ler burada durur; sağlık bilgisi içerdiği için her yeni PDF'te öncekiler silinir.</summary>
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "HastaTakip-PDF");

    /// <summary>Program kapanırken: son açılan PDF de geçici klasörde kalmasın (hâlâ açık olan kalır, sonra silinir).</summary>
    public static void Clean()
    {
        if (!Directory.Exists(Folder)) return;
        foreach (var old in Directory.GetFiles(Folder, "*.pdf"))
        {
            try { File.Delete(old); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public static (string Html, string FileName) Build(MedicalForm form, byte[]? photo, bool summary)
    {
        var name = string.Concat(form[Ek2.Name].Split(Path.GetInvalidFileNameChars())).Trim();
        return summary
            ? (Ek2Html.RenderSummary(form, photo), $"{name} - EK-2 özet.pdf")
            : (Ek2Html.Render(form, photo), $"{name} - EK-2.pdf");
    }

    /// <summary>Muayene formu penceresinde açık formu PDF yapıp açar; kullanıcı açılan pencereden yazdırır ya da istediği yere kaydeder.</summary>
    public static Task<string> OpenAsync(MedicalForm form, byte[]? photo, bool summary) => OpenAsync(Build(form, photo, summary));

    private static async Task<string> OpenAsync((string Html, string FileName) pdf)
    {
        var (html, fileName) = pdf;
        Directory.CreateDirectory(Folder);
        foreach (var old in Directory.GetFiles(Folder, "*.pdf"))
        {
            try { File.Delete(old); }
            catch (IOException) { } // hâlâ açık olan kalır, sonra silinir
            catch (UnauthorizedAccessException) { }
        }
        var path = Path.Combine(Folder, fileName);
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(Folder, $"{Path.GetFileNameWithoutExtension(fileName)} ({i}).pdf");
        await PdfMaker.CreateAsync(html, path);
        PdfMaker.Open(path);
        return path;
    }
}
