using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HastaTakip.Core;

namespace HastaTakip.Desktop.Views;

/// <summary>Giriş penceresi. Hiç kullanıcı yoksa ilk yönetici burada açılır; öbürleri programın Kullanıcılar sayfasından eklenir.</summary>
public partial class LoginWindow : Window
{
    private readonly DispatcherTimer _capsLockCheck = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly IHealthService _service = null!;
    private readonly Shell _shell = new();
    private readonly bool _firstUse;
    private readonly bool _startOverdue;

    public LoginWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Sürüm {typeof(LoginWindow).Assembly.GetName().Version!.ToString(3)}";
        _capsLockCheck.Tick += (_, _) => UpdateCapsLock();
        Activated += (_, _) => { UpdateCapsLock(); _capsLockCheck.Start(); };
        Deactivated += (_, _) => _capsLockCheck.Stop();
        Closed += (_, _) => _capsLockCheck.Stop();
        // Enter onay kutusundayken de giriş yapar; Avalonia'da kutuyu işaretliyordu.
        foreach (var box in new[] { RememberBox, AutoStartBox })
            box.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                Login_Click(null, e);
            }, RoutingStrategies.Tunnel);
    }

    public LoginWindow(IHealthService service, Shell? shell = null, bool startOverdue = false, bool firstUse = false, bool updated = false, string error = "") : this()
    {
        _service = service;
        _shell = shell ?? _shell;
        _startOverdue = startOverdue;
        _firstUse = firstUse;
        if (_firstUse)
        {
            Height = 600;
            HeadText.Text = "İlk kurulum";
            IntroText.Text = "Yönetici hesabını oluşturun; öbür kullanıcıları sonra Kullanıcılar sayfasından eklersiniz.";
            LoginButton.Content = "Hesabı oluştur ve aç";
            FullNamePanel.IsVisible = RepeatPanel.IsVisible = true;
            RememberBox.IsVisible = ForgotButton.IsVisible = false;
        }
        else if (_shell.Settings?.RememberedUser is { Length: > 0 } remembered)
        {
            UsernameBox.Text = remembered;
            RememberBox.IsChecked = _shell.AutoStart is null;
        }
        if (!_firstUse && _shell.AutoStart is { } autoStart)
        {
            RememberBox.Content = "Şifremi kaydet, bir daha sorma";
            AutoStartBox.IsVisible = true;
            AutoStartBox.IsChecked = autoStart.IsOn || _shell.Settings is { AutoStartOff: false };
        }
        _shell.Tray?.Keep(this);
        if (error.Length > 0) Say(error);
        UpdatedText.IsVisible = updated;
        Opened += (_, _) => (_firstUse ? FullNameBox : string.IsNullOrEmpty(UsernameBox.Text) ? UsernameBox : PasswordBox).Focus();
    }

    private void Login_Click(object? sender, RoutedEventArgs e)
    {
        var username = UsernameBox.Text ?? "";
        var password = PasswordBox.Text ?? "";
        try
        {
            if (_firstUse)
            {
                if (password != (RepeatBox.Text ?? "")) throw new UserException("İki şifre aynı değil.");
                _service.CreateFirstUser(username, FullNameBox.Text ?? "", password);
            }
            else
            {
                if (username.Trim().Length == 0 || password.Length == 0) throw new UserException("Kullanıcı adı ve şifre girin.");
                _service.Login(username, password);
                if (_shell.Settings is { } settings)
                {
                    var remember = RememberBox.IsChecked == true;
                    settings.RememberedUser = remember || _shell.AutoStart is not null ? username.Trim() : "";
                    settings.Password = remember && _shell.AutoStart is not null ? password : "";
                    if (_shell.AutoStart is not null) settings.AutoStartOff = AutoStartBox.IsChecked != true;
                    settings.Save();
                }
                _shell.AutoStart?.Set(AutoStartBox.IsChecked == true);
            }
        }
        catch (UserException error)
        {
            Say(error.Message);
            return;
        }
        // Giriş oldu: sabah bildiriminin saati yenilenemese de program açılır (ertesi girişte yeniden denenir).
        try { _shell.Notice?.Renew(); }
        catch (UserException) { }

        var main = new MainWindow(_service, _shell, _startOverdue);
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = main;
        main.Show();
        Close();
    }

    private void Forgot_Click(object? sender, RoutedEventArgs e) => Say("Yöneticinize söyleyin, Kullanıcılar sayfasından yeniler.");

    private void Say(string text)
    {
        ErrorText.Text = text;
        ErrorText.IsVisible = true;
    }

    private void UpdateCapsLock() => CapsLockNote.IsVisible = OperatingSystem.IsWindows() && (GetKeyState(0x14) & 1) != 0;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);
}
