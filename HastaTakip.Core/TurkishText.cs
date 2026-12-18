using System.Globalization;

namespace HastaTakip.Core;

public static class TurkishText
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("tr-TR");
    public static readonly StringComparer Comparer = StringComparer.Create(Culture, ignoreCase: true);

    /// <summary>Aramada büyük/küçük harf ve Türkçe harf ayrımı gözetilmez: "isik" yazınca "Işık" da bulunur.</summary>
    public static string Fold(string text) => string.Create(text.Length, text, static (span, source) =>
    {
        for (var i = 0; i < span.Length; i++)
            span[i] = char.ToLower(source[i], Culture) switch
            {
                'ı' => 'i', 'ş' => 's', 'ğ' => 'g', 'ü' => 'u', 'ö' => 'o', 'ç' => 'c', 'â' => 'a', 'î' => 'i', 'û' => 'u',
                var c => c,
            };
    });

    public static bool Matches(string query, params string[] fields)
    {
        var all = string.Join(' ', fields.Select(Fold));
        return Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => all.Contains(word, StringComparison.Ordinal));
    }
}
