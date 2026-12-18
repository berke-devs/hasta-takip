using System.Diagnostics;
using System.Text;
using HastaTakip.Core;

namespace HastaTakip.Desktop;

/// <summary>
/// Sayfayı Windows'la gelen Microsoft Edge'e (görünmeden) PDF olarak bastırır. Sayfa sağlık bilgisi taşıdığı için geçici klasörde
/// yazılır ve iş bitince silinir.
/// </summary>
internal static class PdfMaker
{
    public static async Task CreateAsync(string html, string pdfPath)
    {
        var edge = FindEdge() ?? throw new UserException("PDF için Microsoft Edge gerekiyor; bu bilgisayarda bulunamadı. Bilgi işleme haber verin.");
        var work = Path.Combine(Path.GetTempPath(), "HastaTakip-pdf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var page = Path.Combine(work, "form.html");
            var output = Path.Combine(work, "form.pdf");
            await File.WriteAllTextAsync(page, html, new UTF8Encoding(false));
            var start = new ProcessStartInfo(edge) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[]
            {
                "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check", "--disable-extensions",
                "--user-data-dir=" + Path.Combine(work, "profil"), "--no-pdf-header-footer", "--print-to-pdf=" + output, new Uri(page).AbsoluteUri,
            }) start.ArgumentList.Add(argument);

            // Başlatılan Edge işi alt sürecine verip hemen çıkar; PDF'i alt süreç yazar. Dosya yazılıp kapanınca hazırdır.
            using var process = Process.Start(start) ?? throw new UserException("PDF hazırlanamadı: Microsoft Edge açılamadı.");
            var deadline = DateTime.UtcNow.AddSeconds(45);
            for (long last = -1; ;)
            {
                if (DateTime.UtcNow > deadline)
                {
                    try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    throw new UserException("PDF hazırlanamadı: Microsoft Edge yanıt vermedi. Yeniden deneyin.");
                }
                await Task.Delay(300);
                if (!File.Exists(output)) continue;
                var length = new FileInfo(output).Length;
                if (length > 0 && length == last && IsClosed(output)) break;
                last = length;
            }
            File.Copy(output, pdfPath, overwrite: true);
        }
        catch (IOException e) { throw new UserException($"PDF yazılamadı: {e.Message}"); }
        finally { await DeleteAsync(work); }
    }

    public static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new UserException($"Dosya hazırlandı ama bu bilgisayarda onu açacak program yok: {path}");
        }
    }

    private static string? FindEdge()
    {
        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        ];
        return roots.Where(r => r.Length > 0).Select(r => Path.Combine(r, "Microsoft", "Edge", "Application", "msedge.exe")).FirstOrDefault(File.Exists);
    }

    private static bool IsClosed(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (IOException) { return false; }
    }

    /// <summary>
    /// Önce sağlık bilgisi taşıyan sayfa ve PDF silinir. Edge'in yan süreçleri profil klasörünü bir süre tutabilir; klasör birkaç kez denenir.
    /// </summary>
    private static async Task DeleteAsync(string folder)
    {
        for (var i = 0; i < 20 && Directory.Exists(folder); i++)
        {
            try
            {
                foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(500); }
        }
    }
}
