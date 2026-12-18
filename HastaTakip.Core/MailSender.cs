using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Security.Authentication;
using System.Text;

namespace HastaTakip.Core;

internal static class MailSender
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>Ayarlardaki bütün adreslere tek mail olarak gönderir. Bilgi ya da gizli kopya alıcısı bilerek yoktur.</summary>
    public static async Task SendAsync(ReminderSettings settings, string password, MailText text)
    {
        using var mail = new MailMessage
        {
            From = new MailAddress(settings.From, "HastaTakip"), Subject = text.Subject, SubjectEncoding = Encoding.UTF8,
            Body = text.Plain, BodyEncoding = Encoding.UTF8,
        };
        var to = MailList.Split(settings.OwnerMail);
        foreach (var address in to) mail.To.Add(to.Count == 1 ? new MailAddress(address, settings.OwnerName) : new MailAddress(address));
        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(text.Html, Encoding.UTF8, MediaTypeNames.Text.Html));

        using var client = new SmtpClient(settings.Host, settings.Port) { EnableSsl = settings.UseTls };
        if (settings.User.Length > 0) client.Credentials = new NetworkCredential(settings.User, password);
        using var limit = new CancellationTokenSource(Timeout);
        try
        {
            await client.SendMailAsync(mail, limit.Token);
        }
        catch (OperationCanceledException)
        {
            throw new UserException("Mail sunucusu 30 saniyede yanıt vermedi. Sunucu adresini ve portu denetleyin.");
        }
        catch (SmtpException e)
        {
            throw new UserException(Explain(e, settings.User.Length > 0));
        }
    }

    private static string Explain(SmtpException e, bool withLogin)
    {
        for (Exception? inner = e.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is AuthenticationException) return $"Sunucuyla şifreli bağlantı kurulamadı: {inner.Message}";
            // Gmail gibi sunucular şifreyi kabul etmeyince "535" deyip bağlantıyı kapatır; .NET yalnız kapanmayı söyler.
            if (withLogin && inner is IOException)
                return "Mail sunucusu girişi kabul etmeyip bağlantıyı kapattı. Kullanıcı adını ve şifreyi denetleyin. "
                    + "Gmail'de hesabın kendi şifresi değil, Google hesabından alınan 16 harfli uygulama şifresi yazılmalıdır.";
        }
        return e.StatusCode switch
        {
            SmtpStatusCode.GeneralFailure => $"Mail sunucusuna ulaşılamadı. Sunucu adresini ve portu denetleyin. ({e.InnerException?.Message ?? e.Message})",
            SmtpStatusCode.MustIssueStartTlsFirst or SmtpStatusCode.ClientNotPermitted => $"Sunucu girişi kabul etmedi. Kullanıcı adını ve şifreyi denetleyin. ({e.Message})",
            SmtpStatusCode.MailboxUnavailable or SmtpStatusCode.MailboxNameNotAllowed => $"Sunucu gönderen ya da alıcı adreslerinden birini kabul etmedi. ({e.Message})",
            _ => $"Mail gönderilemedi: {e.Message}",
        };
    }
}
