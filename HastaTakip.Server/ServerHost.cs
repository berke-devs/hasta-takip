using System.Net;
using HastaTakip.Core;
using HastaTakip.Core.Remote;
using Microsoft.Extensions.FileProviders;

namespace HastaTakip.Server;

public static class ServerHost
{
    public const string ServiceName = "HastaTakip", SetupFile = "HastaTakip-Kurulum.exe";

    public static WebApplication Create(ServerOptions options)
    {
        Directory.CreateDirectory(options.DataFolder);
        Directory.CreateDirectory(options.PackageFolder);
        var log = new ErrorLog(options.DataFolder);
        var sessions = new Sessions();
        var certificate = ServerCertificate.LoadOrCreate(options.DataFolder);
        HealthService.Open(options.DataFolder).Dispose(); // veri dosyası açılamıyorsa hizmet hiç başlamasın
        File.Delete(Path.Combine(options.DataFolder, "kurulum-kodu.txt")); // 3.0.0'dan kalma

        // Kurulu klasörden başka ayar okunmaz: sunucudaki başka programların ortam değişkenleri (ASPNETCORE_URLS gibi) karışmasın.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseKestrelCore().UseKestrelHttpsConfiguration().ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 10_000_000; // Excel'den aktarma birkaç bin kişi olabilir
            k.Listen(IPAddress.Any, options.DownloadPort);
            k.Listen(IPAddress.Any, options.Port, l => l.UseHttps(certificate));
        });
        builder.Services.AddRoutingCore();
        builder.Services.AddWindowsService(o => o.ServiceName = ServiceName);
        builder.Logging.ClearProviders(); // Windows olay günlüğüne yazma
        builder.Services.AddSingleton(options).AddSingleton(sessions).AddSingleton(log);
        builder.Services.AddHostedService<DailyWork>();

        var app = builder.Build();
        app.Lifetime.ApplicationStopped.Register(sessions.Dispose);
        app.Use(async (context, next) =>
        {
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.CacheControl = "no-store";
            // Şifresiz kapıdan yalnız kurulum sayfası ve dosyası çıkar.
            if (!context.Request.IsHttps && context.Request.Path.Value is not ("/" or "/" + SetupFile))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await next(context);
        });
        app.UseRouting();
        app.MapGet("/", () => Results.Content(DownloadPage(options), "text/html; charset=utf-8"));
        app.MapGet("/" + SetupFile, () => Path.Combine(options.PackageFolder, SetupFile) is var path && File.Exists(path)
            ? Results.File(path, "application/octet-stream", SetupFile) : Results.NotFound());
        app.UseStaticFiles(new StaticFileOptions
        {
            RequestPath = "/guncelleme", FileProvider = new PhysicalFileProvider(options.PackageFolder),
            ServeUnknownFileTypes = true, DefaultContentType = "application/octet-stream",
        });
        Api.Map(app, options, sessions, log);
        app.UseEndpoints(_ => { });
        return app;
    }

    private static string DownloadPage(ServerOptions options)
    {
        using var reader = new StreamReader(typeof(ServerHost).Assembly.GetManifestResourceStream("indir.html")!);
        var setup = new FileInfo(Path.Combine(options.PackageFolder, SetupFile));
        return reader.ReadToEnd()
            .Replace("{{hazir}}", setup.Exists ? "" : "hidden").Replace("{{yok}}", setup.Exists ? "hidden" : "")
            .Replace("{{boyut}}", setup.Exists ? $"{setup.Length / 1_048_576} MB" : "").Replace("{{dosya}}", SetupFile);
    }
}
