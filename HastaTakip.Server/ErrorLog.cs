namespace HastaTakip.Server;

/// <summary>Beklenmeyen hatalar Veri\hata.txt'ye yazılır: Windows'un olay günlüğüne ve sunucunun başka yerine dokunulmaz.</summary>
public sealed class ErrorLog(string folder)
{
    private const long MaxSize = 5_000_000;
    private readonly Lock _lock = new();
    private readonly string _path = Path.Combine(folder, "hata.txt");

    public void Write(string where, Exception error)
    {
        lock (_lock)
        {
            if (File.Exists(_path) && new FileInfo(_path).Length > MaxSize) File.Move(_path, _path + ".eski", overwrite: true);
            File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {where}: {error}\n\n");
        }
    }
}
