using System.Net.Http;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HastaTakip.Core.Remote;
using HastaTakip.Desktop.ViewModels;
using HastaTakip.Desktop.Views;
using Velopack;
using Velopack.Sources;

namespace HastaTakip.Desktop;

/// <summary>
/// Sunucudaki yeni sürümü bulur, indirir ve programı onunla yeniden başlatır. Açılışta beklemeden kurar; program açıkken haber verir ve
/// kullanıcının işini bölmeyecek bir an bekler. Güncelleme yapılamazsa program eldeki sürümle çalışır.
/// </summary>
internal sealed partial class Updater
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(6), CheckInterval = TimeSpan.FromMinutes(5);

    /// <summary>Kullanıcı bu kadar süredir programa dokunmuyorsa yeniden başlatmak işini bölmez. Yarım form olabilecek sayfalarda daha uzun.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromMinutes(1), QuietOnForm = TimeSpan.FromMinutes(10);

    private const string Arrived = "Yeni bir güncelleme geldi";

    private readonly UpdateManager _manager;
    private IClassicDesktopStyleApplicationLifetime _desktop = null!;
    private Action<Exception> _log = null!;
    private DispatcherTimer? _timer;
    private UpdateInfo? _ready;
    private NoticeWindow? _notice;
    private DateTime _lastCheck, _lastTouch, _readyAt;
    private bool _checking, _asked;

    public Updater(ServerAddress server) =>
        _manager = new UpdateManager(new SimpleWebSource(server.Url.TrimEnd('/') + "/guncelleme", new PinnedDownloader(server)));

    /// <summary>Bu açılış, güncellemenin yaptığı yeniden başlatma.</summary>
    public static bool Restarted { get; set; }

    /// <returns>Program yeniden başlatılıyorsa true: açılış sürmemeli.</returns>
    public async Task<bool> UpdateAtStartAsync(Action<string> report)
    {
        if (!_manager.IsInstalled) return false; // geliştirme kopyası
        report("Yeni sürüm var mı diye bakılıyor…");
        if (await FindAsync() is not { } update) return false;
        if (Restarted)
        {
            // Az önceki kurulum tutmamış: aynı şeyi sonsuza dek deneyip programı açılmaz yapma.
            Restarted = false;
            throw new InvalidOperationException($"{update.TargetFullRelease.Version} sürümü kurulamadı, eldeki sürümle açılıyor.");
        }

        report("Yeni bir güncelleme geldi, indiriliyor…");
        await _manager.DownloadUpdatesAsync(update, percent => report($"Yeni bir güncelleme geldi, indiriliyor… %{percent}"));
        report("Güncelleme kuruluyor…");
        _manager.ApplyUpdatesAndRestart(update.TargetFullRelease, Environment.GetCommandLineArgs()[1..]);
        return true;
    }

    /// <summary>Program açık kaldıkça sunucuya bakar.</summary>
    public void Watch(IClassicDesktopStyleApplicationLifetime desktop, Action<Exception> log)
    {
        if (!_manager.IsInstalled) return;
        (_desktop, _log) = (desktop, log);
        _lastCheck = _lastTouch = DateTime.UtcNow;
        OnTouch(InputElement.KeyDownEvent);
        OnTouch(InputElement.PointerPressedEvent);
        OnTouch(InputElement.PointerMovedEvent);
        OnTouch(InputElement.PointerWheelChangedEvent);
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, async (_, _) => await Tick());
        _timer.Start();

        void OnTouch<T>(RoutedEvent<T> input) where T : RoutedEventArgs =>
            input.AddClassHandler<TopLevel>((_, _) => _lastTouch = DateTime.UtcNow, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private async Task Tick()
    {
        var now = DateTime.UtcNow;
        if (_ready is null)
        {
            if (_checking || now - _lastCheck < CheckInterval) return;
            _checking = true;
            try { await CheckAsync(); }
            catch (Exception) { } // sunucu kapalı ya da ağ yok: beş dakika sonra yine bakılır
            finally { (_checking, _lastCheck) = (false, DateTime.UtcNow); }
            return;
        }
        if (IsBusy) return;
        var quiet = _desktop.MainWindow is MainWindow { Model.Page: UsersViewModel or SettingsViewModel } ? QuietOnForm : Quiet;
        if (_asked || (now - _readyAt >= Quiet && now - _lastTouch >= quiet)) Restart(_ready);
    }

    private async Task CheckAsync()
    {
        if (await FindAsync() is not { } update) return;
        await Task.Run(() => _manager.DownloadUpdatesAsync(update));
        (_ready, _readyAt) = (update, DateTime.UtcNow);
        Tell(Arrived, $"HastaTakip {update.TargetFullRelease.Version} hazır. Siz bir dakika ara verince program kendini güncelleyip yeniden açılır. Açık kart varsa kapatmanızı bekler.", Ask);
    }

    private void Restart(UpdateInfo update)
    {
        // Kuran program bizim kapanmamızı bekler, kurar, yeniden açar. Önce o başlar: başlayamazsa kullanıcının oturumu bozulmaz.
        try { _manager.WaitExitThenApplyUpdates(update.TargetFullRelease, silent: true, restart: true, [.. Environment.GetCommandLineArgs()[1..].Where(a => a is not ("--geciken" or AutoStart.Option or Tray.HiddenOption)), .. _desktop.MainWindow is { IsVisible: false } ? (string[])[Tray.HiddenOption] : []]); }
        catch (Exception e)
        {
            _log(e);
            (_ready, _asked, _lastCheck) = (null, false, DateTime.UtcNow);
            return;
        }
        _timer!.Stop();
        _desktop.Shutdown();
    }

    /// <summary>Giriş sormadan açılan programda güncellemenin bittiğini söyler.</summary>
    public void TellDone() => Tell("Program güncellendi", $"HastaTakip {_manager.CurrentVersion} sürümüyle yeniden açıldı.", null);

    private void Tell(string title, string text, Action? go)
    {
        _notice?.Close();
        var notice = _notice = new NoticeWindow(title, [text], "", go, "Şimdi güncelle");
        notice.Closed += (_, _) => { if (_notice == notice) _notice = null; };
        notice.Show();
    }

    private void Ask()
    {
        _asked = true;
        if (IsBusy) Dispatcher.UIThread.Post(() => Tell(Arrived, "Açık kartı ya da pencereyi kapatınca program güncellenecek.", null));
    }

    /// <summary>Üstünde başka pencere (kart, dosya seçme, soru) açık olan pencereyi Windows etkisiz tutar.</summary>
    private bool IsBusy => _desktop.Windows.Any(w => w.TryGetPlatformHandle() is { Handle: var handle } && !IsWindowEnabled(handle));

    private async Task<UpdateInfo?> FindAsync()
    {
        var update = await Task.Run(_manager.CheckForUpdatesAsync).WaitAsync(CheckTimeout);
        return update is not null && string.Equals(update.TargetFullRelease.PackageId, _manager.AppId, StringComparison.OrdinalIgnoreCase) ? update : null;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowEnabled(nint window);

    /// <summary>Paketi de yalnız parmak izi tutan sunucudan alır.</summary>
    private sealed class PinnedDownloader(ServerAddress server) : HttpClientFileDownloader
    {
        protected override HttpClientHandler CreateHttpClientHandler() =>
            new() { UseProxy = false, ServerCertificateCustomValidationCallback = (_, certificate, _, _) => server.Accepts(certificate) };
    }
}
