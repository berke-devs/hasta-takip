namespace HastaTakip.Core;

/// <summary>
/// Kontrollerin kaç günde bir isteneceği. Varsayılanlar eski programınkiler ve işyeri hekimliğinin tablosundakiler; yönetici Ayarlar'dan değiştirir. Bütün ekranlar, sayılar ve
/// listeler yalnız buradaki hesabı kullanır: eski programda hesap üç yerde ayrı yazılmıştı ve birbirini tutmuyordu.
/// </summary>
public sealed record ExamRules
{
    public int GeneralDisabled { get; init; } = 165;
    public int GeneralNewHire { get; init; } = 120;
    /// <summary>Vardiyalı kadınlar; işyeri hekimliğinin tablosunda mavi yaka kadınlar.</summary>
    public int GeneralFemaleBlue { get; init; } = 165;
    public int GeneralFemale { get; init; } = 345;
    public int GeneralMale { get; init; } = 730;
    public int ChestXray { get; init; } = 1050;
    public int VisionBlue { get; init; } = 345;
    public int VisionWhite { get; init; } = 1000;
    public int HearingBlue { get; init; } = 345;
    public int HearingWhite { get; init; } = 1000;

    /// <summary>0: bir kez yapılması yeter, tekrarı istenmez (eski programda da süresi yoktu).</summary>
    public int WorkAtHeight { get; init; }

    /// <summary>Sonraki tarihe bu kadar gün kala kontrol "yaklaşıyor" sayılır.</summary>
    public int WarningDays { get; init; } = 30;

    /// <summary>Kişinin bu kontrolü kaç günde bir: hekim kişiye ayrı süre verdiyse o, yoksa kuraldaki süre.</summary>
    public int PeriodDays(Employee employee, ExamType type) => employee.DaysFor(type) ?? RuleDays(employee, type);

    /// <summary>Kuraldaki süre. Sıra önemli: engelli, sonra yeni giren, sonra cinsiyet (eski programın kaydederken uyguladığı sıra).</summary>
    public int RuleDays(Employee employee, ExamType type) => type switch
    {
        ExamType.General when employee.Disabled => GeneralDisabled,
        ExamType.General when employee.NewHire => GeneralNewHire,
        ExamType.General => employee.Gender == Gender.Male ? GeneralMale : employee.Collar == Collar.Blue ? GeneralFemaleBlue : GeneralFemale,
        ExamType.ChestXray => ChestXray,
        ExamType.Vision => employee.Collar == Collar.Blue ? VisionBlue : VisionWhite,
        ExamType.Hearing => employee.Collar == Collar.Blue ? HearingBlue : HearingWhite,
        ExamType.WorkAtHeight => WorkAtHeight,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public ExamStatus Evaluate(Employee employee, ExamType type, DateOnly? last, DateOnly today, DateOnly? planned = null)
    {
        if (type == ExamType.WorkAtHeight && !employee.WorksAtHeight) return new(type, ExamState.NotRequired, last, null, null);
        if (last is not { } done) return new(type, ExamState.Missing, null, null, null);

        var period = PeriodDays(employee, type);
        if (period <= 0 && planned is null) return new(type, ExamState.Ok, done, null, null);

        var next = planned ?? done.AddDays(period);
        var left = next.DayNumber - today.DayNumber;
        var state = left < 0 ? ExamState.Overdue : left <= WarningDays ? ExamState.Soon : ExamState.Ok;
        return new(type, state, done, next, left);
    }
}
