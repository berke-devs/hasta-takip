using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using HastaTakip.Core;

namespace HastaTakip.Desktop;

/// <summary>
/// Hatırlatmayı Windows'un görev zamanlayıcısına yazar: program kapalıyken de çalışsın diye. Görev bu Windows kullanıcısınındır, yönetici
/// izni istemez. Tetikleri: iş günleri her bildirim saati (tek bilgisayarlık kullanımda mail saati de) ve oturum açılışı (o saatte bilgisayar
/// kapalıysa). Bir saatin bildiriminin bir kez çıkmasını görev değil, <see cref="ReminderSchedule.NoticeDue"/> sağlar.
/// </summary>
internal static class ReminderTask
{
    private const int CreateOrUpdate = 6, InteractiveToken = 3;
    private const int NotFound = unchecked((int)0x80070002);

    /// <summary>Ayar açıksa görevi yazar ya da yeniler (program klasörü taşınmış olabilir), kapalıysa siler.</summary>
    public static void Apply(ReminderSettings settings, Instance instance)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
            scheduler.Connect();
            var root = scheduler.GetFolder("\\");
            var times = settings.NoticeTimes.Concat(settings.MailEnabled ? new[] { settings.Time } : []).Distinct().Order().ToList();
            if (settings.Enabled && times.Count > 0) root.RegisterTask(Name(instance), Xml(times, instance), CreateOrUpdate, null, null, InteractiveToken, null);
            else
            {
                try { root.DeleteTask(Name(instance), 0); }
                catch (Exception e) when (e.HResult == NotFound) { } // zaten yok
            }
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or FileNotFoundException)
        {
            throw new UserException($"Windows'un görev zamanlayıcısı ayarı kabul etmedi: {e.Message}");
        }
    }

    public static string Name(Instance instance) => instance.IsDefaultFolder ? "HastaTakip hatırlatma" : $"HastaTakip hatırlatma {instance.Key}";

    private static string Xml(IReadOnlyList<TimeOnly> times, Instance instance)
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var user = $"{Environment.UserDomainName}\\{Environment.UserName}";
        return new XElement(ns + "Task", new XAttribute("version", "1.2"),
            new XElement(ns + "RegistrationInfo", new XElement(ns + "Description", "Geciken ve yaklaşan kontrolleri bildirir. HastaTakip > Ayarlar > Hatırlatma'dan değişir.")),
            new XElement(ns + "Triggers",
                times.Select(time => new XElement(ns + "CalendarTrigger",
                    new XElement(ns + "StartBoundary", DateTime.Today.Add(time.ToTimeSpan()).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)),
                    new XElement(ns + "ScheduleByWeek",
                        new XElement(ns + "DaysOfWeek", ReminderSchedule.Workdays.Select(d => new XElement(ns + d.ToString()))),
                        new XElement(ns + "WeeksInterval", 1)))),
                new XElement(ns + "LogonTrigger", new XElement(ns + "UserId", user), new XElement(ns + "Delay", "PT1M"))),
            new XElement(ns + "Principals",
                new XElement(ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(ns + "UserId", user), new XElement(ns + "LogonType", "InteractiveToken"), new XElement(ns + "RunLevel", "LeastPrivilege"))),
            new XElement(ns + "Settings",
                // Önceki saatin bildirimi ekranda duruyor olabilir: yenisi onu kendisi kapatır.
                new XElement(ns + "MultipleInstancesPolicy", "Parallel"),
                new XElement(ns + "DisallowStartIfOnBatteries", false), new XElement(ns + "StopIfGoingOnBatteries", false),
                new XElement(ns + "StartWhenAvailable", true), new XElement(ns + "ExecutionTimeLimit", "PT0S")),
            new XElement(ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(ns + "Exec",
                    new XElement(ns + "Command", Environment.ProcessPath),
                    new XElement(ns + "Arguments", instance.Arguments("--denetle")),
                    new XElement(ns + "WorkingDirectory", AppContext.BaseDirectory)))).ToString();
    }
}
