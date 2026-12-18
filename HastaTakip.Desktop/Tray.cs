using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using HastaTakip.Desktop.Views;

namespace HastaTakip.Desktop;

/// <summary>
/// Saatin yanındaki simge. Pencerenin çarpısı programı kapatmaz, buraya indirir (kullanıcı isteği, 17.12.2026); simgeye basınca geri gelir.
/// Gerçekten kapatmak simgenin sağ tık menüsündedir. Windows kapanırken ve güncellemede program engel olmadan kapanır.
/// </summary>
public sealed class Tray
{
    /// <summary>Güncelleme, pencere aşağıdayken programı yeniden açtı: yine aşağıda başlar.</summary>
    public const string HiddenOption = "--asagida";

    private readonly ClientSettings _settings;
    private readonly Action _open;

    public Tray(ClientSettings settings, Action open, Action exit)
    {
        (_settings, _open) = (settings, open);
        var show = new NativeMenuItem("HastaTakip'i aç");
        show.Click += (_, _) => open();
        var quit = new NativeMenuItem("Programı tamamen kapat");
        quit.Click += (_, _) => exit();
        var icon = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://HastaTakip/Assets/hastatakip.ico"))),
            ToolTipText = "HastaTakip",
            Menu = new NativeMenu { Items = { show, new NativeMenuItemSeparator(), quit } },
        };
        icon.Clicked += (_, _) => open();
        TrayIcon.SetIcons(Application.Current!, [icon]);
    }

    /// <summary>Pencerenin çarpısı onu kapatmaz, aşağı indirir.</summary>
    public void Keep(Window window) => window.Closing += (_, e) =>
    {
        if (e.IsProgrammatic || e.CloseReason != WindowCloseReason.WindowClosing) return;
        e.Cancel = true;
        // Üstünde kart açıksa gizlenince o kaybolurdu: görev çubuğuna iner.
        if (window.OwnedWindows.Count > 0) window.WindowState = WindowState.Minimized;
        else window.Hide();
        if (_settings.TrayTold) return;
        _settings.TrayTold = true;
        _settings.Save();
        new NoticeWindow("HastaTakip açık kalıyor", ["Program kapanmadı, sağ altta saatin yanındaki simgede duruyor. Simge görünmüyorsa oradaki yukarı oka basın. Açmak için simgeye tıklayın."], "", _open).Show();
    };
}