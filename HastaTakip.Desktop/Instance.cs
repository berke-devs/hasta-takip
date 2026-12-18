using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Threading;

namespace HastaTakip.Desktop;

/// <summary>
/// Programın bu veri klasöründeki örneği. Aynı klasörü iki pencere açmaz; ikinci açılan, birincisine "öne gel" deyip kapanır.
/// </summary>
public sealed partial class Instance
{
    private readonly List<object> _handles = []; // program boyunca yaşar

    public Instance(string folder)
    {
        Folder = folder;
        Key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())))[..16];
    }

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HastaTakip");

    public string Folder { get; }
    public string Key { get; }
    public bool IsDefaultFolder => string.Equals(Folder, DefaultFolder, StringComparison.OrdinalIgnoreCase);

    public bool TryOwn()
    {
        _handles.Add(new Mutex(true, "HastaTakip-" + Key, out var first));
        return first;
    }

    public void On(string signal, Action action)
    {
        var handle = Handle(signal);
        _handles.Add(handle);
        _handles.Add(ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => Dispatcher.UIThread.Post(action), null, Timeout.Infinite, executeOnlyOnce: false));
    }

    public void Send(string signal)
    {
        // Kullanıcının az önce tıkladığı program biziz: öne gelme hakkını açık olana devret, yoksa yalnız görev çubuğunda yanıp söner.
        if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(-1);
        using var handle = Handle(signal);
        handle.Set();
    }

    /// <summary>Programı aynı veri klasörüyle bir daha açar.</summary>
    public void Launch(string option) => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Arguments(option)) { UseShellExecute = false });

    public string Arguments(string option) => IsDefaultFolder ? option : $"{option} --veri \"{Folder}\"";

    private EventWaitHandle Handle(string signal) => new(false, EventResetMode.AutoReset, $"HastaTakip-{signal}-{Key}");

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}
