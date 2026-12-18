namespace HastaTakip.Server;

/// <summary>
/// Seçenekler: --klasor (altında Veri ve Paketler; varsayılan, programın bir üst klasörü), --indirme-portu, --port. Sunucudaki başka
/// programların ayarlarına bakılmaz, kendi portlarından başkası dinlenmez.
/// </summary>
/// <param name="DownloadPort">Yalnız kurulum sayfası; şifresizdir, veri vermez.</param>
/// <param name="Port">Programın konuştuğu şifreli bağlantı.</param>
public sealed record ServerOptions(string Folder, int DownloadPort = 5270, int Port = 5271)
{
    public string DataFolder => Path.Combine(Folder, "Veri");
    public string PackageFolder => Path.Combine(Folder, "Paketler");

    public static ServerOptions Parse(string[] args)
    {
        string? Get(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        var options = new ServerOptions(Path.GetFullPath(Get("--klasor") ?? Path.Combine(AppContext.BaseDirectory, "..")));
        if (Get("--indirme-portu") is { } download) options = options with { DownloadPort = int.Parse(download) };
        if (Get("--port") is { } port) options = options with { Port = int.Parse(port) };
        return options;
    }
}
