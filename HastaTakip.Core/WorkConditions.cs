namespace HastaTakip.Core;

/// <param name="Text">Forma ve PDF'e yazılan ifade, İSG programındaki "Muayene Sonuç" listesindeki yazımıyla (aktarılan formlarda da böyle durur).</param>
public sealed record WorkCondition(string Label, string Text);

/// <summary>
/// Formun sonundaki çalışma koşulları: her satırda en çok biri seçilir. Hepsi <see cref="Ek2.Conditions"/> alanında virgülle ayrılmış tek yazıdır;
/// listede olmayan ifade de aynı alanda durur.
/// </summary>
public static class WorkConditions
{
    private const string Can = "Çalışabilir", Cannot = "Çalışamaz";
    public const string Unfit = "ÇALIŞMAYA DEVAM EDEMEZ";

    public static readonly (string Title, WorkCondition[] Options)[] Groups =
    [
        ("Gece", [new(Can, "GECE ÇALIŞABİLİR"), new(Cannot, "GECE ÇALIŞAMAZ")]),
        ("Gürültülü alanda", [new(Can, "GÜRÜLTÜLÜ ALANDA ÇALIŞABİLİR"), new(Cannot, "GÜRÜLTÜLÜ ALANDA ÇALIŞAMAZ")]),
        ("Kapalı alanda", [new(Can, "KAPALI ALANDA ÇALIŞABİLİR"), new(Cannot, "KAPALI ALANDA ÇALIŞAMAZ")]),
        ("Tozlu alanda", [new(Can, "TOZLU ALANDA ÇALIŞABİLİR")]),
        ("Vardiyalı", [new(Can, "VARDİYALI ÇALIŞABİLİR"), new(Cannot, "VARDİYALI ÇALIŞAMAZ")]),
        ("Yeraltında", [new(Can, "YERALTINDA ÇALIŞABİLİR"), new(Cannot, "YERALTINDA ÇALIŞAMAZ")]),
        ("Yüksekte", [new(Can, "YÜKSEKTE ÇALIŞABİLİR"), new(Cannot, "YÜKSEKTE ÇALIŞAMAZ")]),
        ("Genel", [new("Çalışmaya devam edemez", Unfit)]),
    ];

    /// <summary>Kayıtlı yazıdan her satırın seçimi (yoksa boş) ve listede olmayan kısım. Aynı satırdan ikinci ifade de listede olmayana kalır, kaybolmaz.</summary>
    public static (string[] Chosen, string Other) Read(string text)
    {
        var chosen = new string[Groups.Length];
        Array.Fill(chosen, "");
        var other = new List<string>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var key = TurkishText.Fold(part.TrimEnd('.', ' '));
            var i = Array.FindIndex(Groups, g => g.Options.Any(o => TurkishText.Fold(o.Text) == key));
            if (i >= 0 && chosen[i].Length == 0) chosen[i] = Groups[i].Options.First(o => TurkishText.Fold(o.Text) == key).Text;
            else other.Add(part);
        }
        return (chosen, string.Join(", ", other));
    }

    public static string Join(IEnumerable<string> chosen, string other) => string.Join(", ", chosen.Append(other.Trim()).Where(x => x.Length > 0));

    public static bool IsUnfit(string text) => Read(text).Chosen[^1].Length > 0;
}