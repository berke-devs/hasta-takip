using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using HastaTakip.Core;
using HastaTakip.Core.Remote;
using HastaTakip.Desktop.Views;

namespace HastaTakip.Desktop;

/// <summary>
/// Programın yanında sunucu.json varsa veri sunucudadır (kullanıcılara dağıtılan kurulum); yoksa bu bilgisayardaki dosyadadır
/// (geliştirme) ya da uydurmadır (--demo). --veri, kayıtların ya da sunuculu kullanımda yalnız bu bilgisayarın ayarlarının klasörünü değiştirir.
/// </summary>
public sealed class App : Application
{
    private const string Show = "Goster", ShowOverdue = "Geciken", NewNotice = "Bildirim";

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = TurkishText.Culture;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = TurkishText.Culture;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            var demo = args.Contains("--demo");
            var chosen = Array.IndexOf(args, "--veri") is >= 0 and var i && i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : null;
            var instance = new Instance(demo ? Path.Combine(Path.GetTempPath(), "HastaTakip-Demo-" + Guid.NewGuid().ToString("N")) : chosen ?? Instance.DefaultFolder);
            var server = demo ? null : ServerAddress.Find(AppContext.BaseDirectory);
            if (args.Contains("--denetle")) Dispatcher.UIThread.Post(() => _ = Check(desktop, instance, server));
            else Start(desktop, instance, server, demo, startOverdue: args.Contains("--geciken"), atLogon: args.Contains(AutoStart.Option), hidden: args.Contains(Tray.HiddenOption));
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static void Start(IClassicDesktopStyleApplicationLifetime desktop, Instance instance, ServerAddress? server, bool demo, bool startOverdue, bool atLogon, bool hidden)
    {
        if (!instance.TryOwn())
        {
            instance.Send(startOverdue ? ShowOverdue : Show);
            Dispatcher.UIThread.Post(() => desktop.Shutdown());
            return;
        }

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            // Avalonia tıklama olaylarındaki hatayı sarmalayarak verir.
            var error = e.Exception is TargetInvocationException { InnerException: { } inner } ? inner : e.Exception;
            // Kullanıcıya yazılmış haber (sunucuya ulaşılamadı, yetki yok) olduğu gibi gösterilir. Beklenmeyen hata programı kapatmaz:
            // ayrıntı dosyaya, kısa haber ekrana.
            var window = error is UserException known ? new MessageWindow("İşlem yapılamadı", known.Message)
                : new MessageWindow("Beklenmeyen bir hata oldu", $"Yaptığınız son işi denetleyin.\nAyrıntı: {WriteError(instance, error)}");
            if (desktop.Windows.LastOrDefault(w => w.IsActive) is { } owner) window.ShowDialog(owner);
            else window.Show();
        };
        desktop.Exit += (_, _) => PersonPdf.Clean();
        instance.On(Show, () => ComeForward(desktop, overdue: false));
        instance.On(ShowOverdue, () => ComeForward(desktop, overdue: true));

        // Demo, asıl programla karışmasın diye turuncu simgeli.
        if (demo)
        {
            var icon = new WindowIcon(AssetLoader.Open(new Uri("avares://HastaTakip/Assets/hastatakip-demo.ico")));
            Current!.Styles.Add(new Style(x => x.OfType<Window>()) { Setters = { new Setter(Window.IconProperty, icon) } });
        }

        Action<ReminderSettings>? applyTask = !demo ? s => ReminderTask.Apply(s, instance) : null;
        if (server is null) StartLocal(desktop, instance, demo, startOverdue, applyTask);
        else StartRemote(desktop, instance, server, startOverdue, atLogon, hidden && !startOverdue, applyTask);
    }

    private static void StartRemote(IClassicDesktopStyleApplicationLifetime desktop, Instance instance, ServerAddress server, bool startOverdue,
        bool atLogon, bool hidden, Action<ReminderSettings>? applyTask)
    {
        var settings = new ClientSettings(instance.Folder);
        var service = new RemoteHealthService(server);
        var shell = new Shell(settings, null, applyTask is null ? null : new DesktopNotice(service, settings, applyTask), new AutoStart(instance),
            new Tray(settings, () => ComeForward(desktop, overdue: false), () => desktop.TryShutdown()));
        if (!settings.AutoStartOff)
        {
            try { shell.AutoStart!.Set(true); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { WriteError(instance, e); } // şirket ilkesi yasaklamış olabilir, program yine açılır
        }
        var updater = new Updater(server);
        desktop.Exit += (_, _) => service.Dispose();
        if (!hidden) desktop.MainWindow = new StartWindow(OpenPatiently);
        else
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.UIThread.Post(async () =>
            {
                try { await OpenPatiently(_ => { }); }
                catch (UserException)
                {
                    hidden = false; // açılamadı: nedeni ve "Yeniden dene" görünsün
                    desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
                    (desktop.MainWindow = new StartWindow(OpenPatiently)).Show();
                }
            });
        }

        async Task OpenPatiently(Action<string> report)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await Open(report);
                    return;
                }
                catch (ServerUnreachableException) when ((atLogon || hidden) && attempt < 12)
                {
                    report("Sunucu bekleniyor…"); // bilgisayar yeni açıldı, ağ birazdan gelir
                    await Task.Delay(TimeSpan.FromSeconds(10));
                }
            }
        }

        async Task Open(Action<string> report)
        {
            try
            {
                if (await updater.UpdateAtStartAsync(report)) return;
            }
            catch (Exception e) // güncellenemedi: eldeki sürümle açılır
            {
                if (!atLogon) WriteError(instance, e);
            }
            report("Sunucuya bağlanılıyor…");
            var firstUse = await Task.Run(() => service.NeedsFirstUser);
            var error = firstUse ? "" : await EnterSaved(report);
            Window window = service.CurrentUser is not null ? new MainWindow(service, shell, startOverdue)
                : new LoginWindow(service, shell, startOverdue, firstUse, Updater.Restarted, error);
            desktop.MainWindow = window;
            // Buradan sonra programı yalnız simgenin menüsü, güncelleme ya da Windows kapatır.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (!hidden) window.Show();
            if (Updater.Restarted && window is MainWindow && !hidden) updater.TellDone();
            updater.Watch(desktop, e => WriteError(instance, e));
        }

        // Kayıtlı şifreyle girer. Giremezse nedenini döner, giriş penceresi onu gösterir.
        async Task<string> EnterSaved(Action<string> report)
        {
            if (settings.RememberedUser.Length == 0 || settings.Password.Length == 0) return "";
            report("Giriş yapılıyor…");
            try { await Task.Run(() => service.Login(settings.RememberedUser, settings.Password)); }
            catch (UserException e) when (e is not ServerUnreachableException)
            {
                // Şifre değişmiş: her açılışta yanlış deneyip hesabı kilitleme. Başka hatada (sunucu güncelleniyor…) şifre kalır.
                if (e.Message == HealthService.WrongLogin)
                {
                    settings.Password = "";
                    settings.Save();
                }
                return $"Kayıtlı şifreyle girilemedi. {e.Message}";
            }
            try { shell.Notice?.Renew(); }
            catch (UserException e) { WriteError(instance, e); } // sabah bildiriminin saati yenilenemedi, program yine açılır
            return "";
        }
    }

    private static void StartLocal(IClassicDesktopStyleApplicationLifetime desktop, Instance instance, bool demo, bool startOverdue, Action<ReminderSettings>? applyTask)
    {
        HealthService service;
        try
        {
            service = demo ? HealthService.OpenDemo(instance.Folder) : HealthService.Open(instance.Folder);
            if (!demo) service.DailyBackup();
        }
        catch (Exception e) when (e is UserException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            desktop.MainWindow = new MessageWindow("HastaTakip açılamadı", e.Message);
            return;
        }
        desktop.Exit += (_, _) =>
        {
            service.Dispose();
            if (demo) Directory.Delete(instance.Folder, recursive: true);
        };

        // Program klasörü taşındıysa görev eski yeri gösterir: her açılışta yenilenir.
        if (applyTask is not null && service.Reminders.Enabled)
        {
            try { applyTask(service.Reminders); }
            catch (UserException e) { WriteError(instance, e); }
        }
        desktop.MainWindow = demo ? new MainWindow(service, new Shell(), startOverdue, demo: true)
            : new LoginWindow(service, new Shell(new ClientSettings(instance.Folder), applyTask), startOverdue, service.NeedsFirstUser);
    }

    /// <summary>Windows'un görevi çalıştırdı (--denetle): bu saatin bildirimi daha çıkmadıysa çıkarır, yoksa sessizce kapanır.</summary>
    private static async Task Check(IClassicDesktopStyleApplicationLifetime desktop, Instance instance, ServerAddress? server)
    {
        try
        {
            IReadOnlyList<string> lines;
            var warning = "";
            bool overdue;
            // Saat ile oturum açılışı üst üste gelirse iki kez denetlenmesin.
            using (new Mutex(true, "HastaTakip-Denetim-" + instance.Key, out var first))
            {
                if (!first) { desktop.Shutdown(); return; }
                var settings = new ClientSettings(instance.Folder);
                if (server is not null)
                {
                    if (await AskServer(settings, server, instance) is not { } notice) { desktop.Shutdown(); return; }
                    (lines, overdue) = (notice.Lines, notice.HasOverdue);
                }
                else
                {
                    // Tek bilgisayarlık kullanım: maili de bu görev atar.
                    if (!File.Exists(Path.Combine(instance.Folder, HealthService.FileName))) { desktop.Shutdown(); return; }
                    using var service = HealthService.Open(instance.Folder);
                    if (service.Reminders is not { Enabled: true } reminders) { desktop.Shutdown(); return; }
                    if (service.IsReminderDue && await service.RunRemindersAsync(retryDelay: TimeSpan.FromMinutes(1)) is { MailError.Length: > 0 } result)
                        warning = $"Hatırlatma maili gönderilemedi. {result.MailError}";
                    var due = ReminderSchedule.NoticeDue(reminders.NoticeTimes, settings.LastNoticeAt, DateTime.Now);
                    if (!due && warning.Length == 0) { desktop.Shutdown(); return; }
                    if (due)
                    {
                        settings.LastNoticeAt = DateTime.Now;
                        settings.Save();
                    }
                    var digest = service.CollectReminders();
                    (lines, overdue) = (digest.Lines, digest.OverduePeople > 0);
                }
            }
            if (lines.Count == 0 && warning.Length == 0) { desktop.Shutdown(); return; }
            ShowNotice(instance, "Muayene hatırlatması", lines, warning, () => instance.Launch(overdue ? "--geciken" : "--takip"));
        }
        catch (Exception e)
        {
            // Kimse ekran başında değilken olur: iz bırakmadan kapanmasın.
            ShowNotice(instance, "Muayene denetimi yapılamadı", [e is UserException or IOException ? e.Message : $"Ayrıntı: {WriteError(instance, e)}"], "", null);
        }
    }

    /// <summary>
    /// Bu saatin bildirimi bu bilgisayarda daha çıkmadıysa onu, yoksa null döner. Yönetici saatleri değiştirdiyse Windows görevini de yeniler.
    /// Oturum yeni açıldıysa ağ için iki kez daha dener.
    /// </summary>
    private static async Task<ReminderNotice?> AskServer(ClientSettings settings, ServerAddress server, Instance instance)
    {
        if (settings.NoticeKey.Length == 0 || !ReminderSchedule.IsWorkday(DateTime.Now)) return null;
        using var service = new RemoteHealthService(server);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var notice = await Task.Run(() => service.GetNotice(settings.NoticeKey));
                if (!notice.Enabled) return null;
                if (ReminderSchedule.Text(notice.AllTimes) is var times && times != settings.NoticeTimes)
                {
                    try
                    {
                        ReminderTask.Apply(new ReminderSettings { Enabled = true, NoticeTimes = notice.AllTimes }, instance);
                        settings.NoticeTimes = times;
                        settings.Save();
                    }
                    catch (UserException e) { WriteError(instance, e); } // eski saatlerle sürer, sonraki girişte yeniden denenir
                }
                if (!ReminderSchedule.NoticeDue(notice.AllTimes, settings.LastNoticeAt, DateTime.Now)) return null;
                settings.LastNoticeAt = DateTime.Now;
                settings.Save();
                return notice;
            }
            catch (UserException) when (attempt < 3) { await Task.Delay(TimeSpan.FromMinutes(1)); }
        }
    }

    private static void ShowNotice(Instance instance, string title, IReadOnlyList<string> lines, string warning, Action? open)
    {
        instance.Send(NewNotice); // dünden kalan bildirim kapansın
        var window = new NoticeWindow(title, lines, warning, open);
        window.Show();
        instance.On(NewNotice, window.Close);
    }

    private static void ComeForward(IClassicDesktopStyleApplicationLifetime desktop, bool overdue)
    {
        if (desktop.MainWindow is not { } window) return;
        if (!window.IsVisible) window.Show(); // çarpıyla aşağı inmişti
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        // Açık bir kart varsa yarım kalan iş bozulmasın: yalnız öne gelir.
        if (overdue && window is MainWindow main && main.OwnedWindows.Count == 0 && main.Model.MayLeavePage) main.Model.ShowOverdue();
        (window.OwnedWindows.LastOrDefault() ?? window).Activate();
    }

    private static string WriteError(Instance instance, Exception error)
    {
        Directory.CreateDirectory(instance.Folder);
        var file = Path.Combine(instance.Folder, "hata.txt");
        File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {error}\n\n");
        return file;
    }
}
