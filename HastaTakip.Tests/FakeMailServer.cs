using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>Yalnız bu bilgisayarda (127.0.0.1) dinleyen sahte mail sunucusu: geleni saklar, hiçbir yere iletmez.</summary>
internal sealed partial class FakeMailServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public FakeMailServer()
    {
        _listener.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await _listener.AcceptTcpClientAsync();
                try { await Talk(client); }
                catch (IOException) { } // istemci bağlantıyı kapattı; sıradakini dinle
            }
        });
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public List<(List<string> To, string Subject, string Text)> Mails { get; } = [];
    public void Dispose() => _listener.Dispose();

    private async Task Talk(TcpClient client)
    {
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        async Task Say(string line) => await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n"));
        var to = new List<string>();
        await Say("220 deneme");
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase)) to.Add(line[8..].Trim('<', '>', ' '));
            if (line.StartsWith("DATA", StringComparison.OrdinalIgnoreCase))
            {
                await Say("354 yaz");
                var data = new StringBuilder();
                while (await reader.ReadLineAsync() is { } part && part != ".") data.Append(part).Append('\n');
                Mails.Add((to, Subject(data.ToString()), Body(data.ToString())));
                to = [];
            }
            await Say(line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase) ? "221 bitti" : "250 tamam");
            if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase)) return;
        }
    }

    /// <summary>Türkçe harf içermeyen konu kodlanmadan gelir.</summary>
    private static string Subject(string mail)
    {
        var header = SubjectHeader().Match(mail).Value;
        return EncodedWord().IsMatch(header)
            ? string.Concat(EncodedWord().Matches(header).Select(m => Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value))))
            : header["Subject: ".Length..];
    }

    private static string Body(string mail) =>
        string.Join("\n=====\n", Base64Part().Matches(mail).Select(m => Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value.Replace("\n", "")))));

    [GeneratedRegex(@"^Subject:.*(\n[ \t].*)*", RegexOptions.Multiline)] private static partial Regex SubjectHeader();
    [GeneratedRegex(@"=\?utf-8\?B\?([^?]+)\?=", RegexOptions.IgnoreCase)] private static partial Regex EncodedWord();
    [GeneratedRegex(@"Content-Transfer-Encoding: base64\n\n([A-Za-z0-9+/=\n]+)")] private static partial Regex Base64Part();
}
