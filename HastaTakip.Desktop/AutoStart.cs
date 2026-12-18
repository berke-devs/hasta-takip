using Microsoft.Win32;

namespace HastaTakip.Desktop;

/// <summary>Bilgisayar açılınca programın da açılması. Yalnız bu Windows kullanıcısını etkiler. Kendiliğinden açıktır (kullanıcı isteği, 17.12.2026), giriş penceresindeki kutuyla kapatılır.</summary>
public sealed class AutoStart(Instance instance)
{
    /// <summary>Windows açılışında ağ geç gelebilir: program sunucuyu hemen bulamazsa bekler.</summary>
    public const string Option = "--acilista";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private string Name => instance.IsDefaultFolder ? "HastaTakip" : "HastaTakip-" + instance.Key;

    public bool IsOn
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) is not null;
        }
    }

    public void Set(bool on)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(Name, $"\"{Environment.ProcessPath}\" {instance.Arguments(Option)}");
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
