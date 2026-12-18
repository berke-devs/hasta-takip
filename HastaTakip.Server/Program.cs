using System.Globalization;
using HastaTakip.Core;
using HastaTakip.Core.Remote;
using HastaTakip.Server;

// HastaTakip'in sunucu programı: Windows hizmeti olarak çalışır. Kurulumu sunucu-kurulum\kur.ps1 yapar.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = TurkishText.Culture;
if (args is ["--sertifika", var target])
{
    // yayinla.ps1: sertifikayı önceden üretir, parmak izi istemci paketine yazılır
    using var certificate = ServerCertificate.LoadOrCreate(target);
    Console.WriteLine(Wire.Fingerprint(certificate));
    return;
}
var options = ServerOptions.Parse(args);
try
{
    await using var app = ServerHost.Create(options);
    await app.RunAsync();
}
catch (Exception e)
{
    // Hizmet açılamazsa nedeni kaybolmasın.
    Directory.CreateDirectory(options.DataFolder);
    new ErrorLog(options.DataFolder).Write("Sunucu açılamadı", e);
    throw;
}
