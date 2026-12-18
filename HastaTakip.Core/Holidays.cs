namespace HastaTakip.Core;

/// <param name="Name">Önceki gün yazının başında: "Yarın Yılbaşı."</param>
/// <param name="Wish">Programda geçen kutlama yazısı.</param>
/// <param name="HalfDayBefore">Bir gün öncesi öğleden sonra da tatildir (bayram arefesi, 28 Ekim).</param>
public sealed record Holiday(string Name, string Wish, DateOnly Start, DateOnly End, bool HalfDayBefore = false);

/// <summary>Türkiye'nin resmî tatilleri (2429 sayılı kanun) ve tatilden bir gün önce programda geçen kutlama.</summary>
public static class Holidays
{
    /// <summary>
    /// Ramazan ve Kurban Bayramı'nın birinci günleri. Kaynak: Diyanet, vakithesaplama.diyanet.gov.tr "Dinî günler listesi" (17.12.2026'da okundu).
    /// Hesapla bulunmaz, Diyanet'in listesinden yazılır; 2033 ve sonrası eklenmeli.
    /// </summary>
    private static readonly (DateOnly Ramazan, DateOnly Kurban)[] Religious =
    [
        (new(2027, 3, 9), new(2027, 5, 16)), (new(2028, 2, 26), new(2028, 5, 5)), (new(2029, 2, 14), new(2029, 4, 24)),
        (new(2030, 2, 4), new(2030, 4, 13)), (new(2031, 1, 24), new(2031, 4, 2)), (new(2032, 1, 14), new(2032, 3, 22)),
    ];

    private const string FeastWish = "Sevdiklerinizle birlikte sağlık, huzur ve mutluluk dolu bir bayram dileriz.";

    public static IReadOnlyList<Holiday> In(int year)
    {
        Holiday Day(int month, int day, string name, string wish, bool half = false) => new(name, wish, new(year, month, day), new(year, month, day), half);
        return
        [
            .. new[]
            {
                Day(1, 1, "Yılbaşı", "Yeni yılınız kutlu olsun! Sağlık, huzur ve mutluluk dolu bir yıl dileriz."),
                Day(4, 23, "Ulusal Egemenlik ve Çocuk Bayramı", "23 Nisan Ulusal Egemenlik ve Çocuk Bayramımız kutlu olsun!"),
                Day(5, 1, "Emek ve Dayanışma Günü", "1 Mayıs Emek ve Dayanışma Günümüz kutlu olsun!"),
                Day(5, 19, "Atatürk'ü Anma, Gençlik ve Spor Bayramı", "19 Mayıs Atatürk'ü Anma, Gençlik ve Spor Bayramımız kutlu olsun!"),
                Day(7, 15, "Demokrasi ve Millî Birlik Günü", "15 Temmuz Demokrasi ve Millî Birlik Günü'nde şehitlerimizi rahmetle, gazilerimizi şükranla anıyoruz."),
                Day(8, 30, "Zafer Bayramı", "30 Ağustos Zafer Bayramımız kutlu olsun!"),
                Day(10, 29, "Cumhuriyet Bayramı", "29 Ekim Cumhuriyet Bayramımız kutlu olsun!", half: true),
            }
            .Concat(Religious.Where(x => x.Ramazan.Year == year).SelectMany(x => new Holiday[]
            {
                new("Ramazan Bayramı", $"Ramazan Bayramınız kutlu olsun! {FeastWish}", x.Ramazan, x.Ramazan.AddDays(2), true),
                new("Kurban Bayramı", $"Kurban Bayramınız kutlu olsun! {FeastWish}", x.Kurban, x.Kurban.AddDays(3), true),
            }))
            .OrderBy(h => h.Start),
        ];
    }

    /// <summary>
    /// Bugün geçecek kutlama; yoksa "". Tatilden bir gün önce çıkar, tatil bitene kadar kalır. Önceki gün hafta sonu ya da başka tatilse
    /// kimse görmez: son iş gününden başlar.
    /// </summary>
    public static string Message(DateOnly today)
    {
        var all = In(today.Year).Concat(In(today.Year + 1)).ToList();
        var texts = all.Where(h => From(h, all) <= today && today <= h.End).Select(h => today >= h.Start ? h.Wish : $"{Info(h, today)} {h.Wish}");
        return string.Join("      •      ", texts);
    }

    /// <summary>Sıradaki tatilin ilk günkü yazısı: demoda yazının nasıl geçtiği her gün görülsün.</summary>
    public static string Sample(DateOnly today)
    {
        var all = In(today.Year).Concat(In(today.Year + 1)).ToList();
        return Message(From(all.First(h => h.Start > today), all));
    }

    private static DateOnly From(Holiday holiday, List<Holiday> all)
    {
        var day = FirstDay(holiday).AddDays(-1);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || all.Any(h => h.Start <= day && day <= h.End)) day = day.AddDays(-1);
        return day;
    }

    private static DateOnly FirstDay(Holiday holiday) => holiday.HalfDayBefore ? holiday.Start.AddDays(-1) : holiday.Start;

    private static string Info(Holiday holiday, DateOnly today) =>
        $"{(holiday.Start == today.AddDays(1) ? "Yarın" : holiday.Start.ToString("d MMMM dddd", TurkishText.Culture))} {holiday.Name}.";
}