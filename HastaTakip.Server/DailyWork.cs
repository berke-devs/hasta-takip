using HastaTakip.Core;

namespace HastaTakip.Server;

/// <summary>Dakikada bir bakar: günün yedeği alınmadıysa alır, mail günü ve saati geldiyse alıcılara maili atar.</summary>
public sealed class DailyWork(ServerOptions options, Sessions sessions, ErrorLog log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var wait = TimeSpan.FromMinutes(1);
            try
            {
                sessions.RemoveIdle();
                using var service = HealthService.Open(options.DataFolder);
                // Yedek alınamasa da (disk dolu…) sabah maili gitsin.
                try { service.DailyBackup(); }
                catch (Exception e)
                {
                    Write("Günlük yedek", e);
                    wait = TimeSpan.FromMinutes(30);
                }
                if (service.IsReminderDue) await service.RunRemindersAsync(retryDelay: TimeSpan.FromMinutes(1));
            }
            catch (Exception e)
            {
                Write("Günlük iş", e);
                wait = TimeSpan.FromMinutes(30);
            }
            try { await Task.Delay(wait, stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Hata dosyasına yazılamasa da döngü dursun istenmez: durursa hizmet de kapanır.</summary>
    private void Write(string where, Exception error)
    {
        try { log.Write(where, error); }
        catch { }
    }
}
