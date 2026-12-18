using Avalonia;
using Avalonia.Controls;
using HastaTakip.Core;
using Velopack;

namespace HastaTakip.Desktop;

/// <summary>
/// Seçenekler: --demo uydurma verilerle, geçici bir klasörde açar; --veri "klasör" veri klasörünü değiştirir
/// (varsayılan %LOCALAPPDATA%\HastaTakip); --geciken gecikenlerin listesiyle açar; --acilista Windows açılışında sunucuyu bekler; --asagida penceresiz, saatin yanındaki simgede başlar; --denetle sabah denetimini yapar (Windows görevi kullanır).
/// </summary>
internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Kurulum, güncelleme ve kaldırma adımları programı kendi bayraklarıyla çalıştırır; pencere açılmadan burada biterler.
        // İndirilmiş güncellemeyi Velopack açılışta kendisi kurmasın: sabah denetimi, açık duran programı kapatabilirdi.
        var velopack = VelopackApp.Build().SetAutoApplyOnStartup(false).OnRestarted(_ => Updater.Restarted = true);
        if (OperatingSystem.IsWindows())
            velopack = velopack.OnBeforeUninstallFastCallback(_ =>
            {
                var instance = new Instance(Instance.DefaultFolder);
                new AutoStart(instance).Set(false);
                ReminderTask.Apply(new ReminderSettings { Enabled = false }, instance);
            });
        velopack.Run();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnLastWindowClose);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
