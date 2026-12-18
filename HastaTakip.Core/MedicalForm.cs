using System.Globalization;

namespace HastaTakip.Core;

/// <summary>
/// Bir çalışanın işe giriş/periyodik muayene formu (EK-2). Alanlar anahtar-değer olarak saklanır: forma alan eklemek veritabanını
/// değiştirmez. Ad, TC no, cinsiyet ve bölüm kaydederken çalışan kartından yazılır.
/// </summary>
/// <param name="Version">Kayıtlı formun kaçıncı hâli: siz açıkken başkası değiştirdiyse kayıt reddedilir.</param>
/// <param name="By">Son kaydedenin adı.</param>
public sealed record MedicalForm(long Id, long EmployeeId, DateOnly Date, IReadOnlyDictionary<string, string> Values, int Version = 0, string By = "",
    DateTime? At = null)
{
    public string this[string key] => Values.TryGetValue(key, out var value) ? value : "";
}

public enum FieldKind { Text, YesNo, HaveNot }

public sealed record FormField(string Key, string Label, FieldKind Kind = FieldKind.Text)
{
    /// <summary>Açıklama sütununun anahtarı (Hayır/Evet sorularında).</summary>
    public string NoteKey => Key + "_not";
}

/// <summary>EK-2 formunun alanları, basılı formdaki sırasıyla ve yazısıyla.</summary>
public static class Ek2
{
    public const string Yes = "Evet", No = "Hayır", Have = "Var", HaveNot = "Yok";
    public const string Normal = "Normal Fiziksel Muayene";

    /// <summary>Çalışan kartından gelir; formda değiştirilmez.</summary>
    public const string Name = "ad_soyad", NationalId = "tc", Gender = "cinsiyet", Department = "bolum";
    public const string Doctor = "hekim", FitFor = "sonuc_is", FitIf = "sonuc_sart";

    /// <summary>Hekimin çalışma koşulları (gece, yüksekte, gürültülü alanda çalışabilir/çalışamaz…); basılı EK-2'de yeri yok, doluysa sonucun altına yazılır.</summary>
    public const string Conditions = "sonuc_kosul";
    public const string Smoking = "an_sigara", Alcohol = "an_alkol", Height = "fm_boy", Weight = "fm_kilo", Bmi = "fm_bmi";
    public const string Xray = "lab_radyolojik", Audiometry = "lab_odyometre";

    public static readonly FormField[] Workplace =
    [
        new("isyeri_unvan", "Ünvanı"), new("isyeri_sgk", "SGK Sicil No"), new("isyeri_adres", "Adresi"), new("isyeri_tel", "Tel No"),
        new("isyeri_faks", "Faks No"), new("isyeri_eposta", "E-posta"),
    ];

    /// <summary>İlk formda işyeri bilgileri; sonra her yeni form bir önceki formdakini alır.</summary>
    public static readonly IReadOnlyDictionary<string, string> DefaultWorkplace = new Dictionary<string, string>
    {
        ["isyeri_unvan"] = "ÖRNEK AMBALAJ SAN. VE TİC. A.Ş.",
        ["isyeri_sgk"] = "00000000000000000000000000",
        ["isyeri_adres"] = "ÖRNEK MAHALLESİ DENEME SOKAK NO:1 - 34000 MERKEZ / İSTANBUL",
        ["isyeri_tel"] = "0212 000 00 00",
        ["isyeri_faks"] = "0212 000 00 01",
        ["isyeri_eposta"] = "info@ornek.com",
    };

    public static readonly FormField[] Personal =
    [
        new("dogum", "Doğum Yeri ve Tarihi"), new("egitim", "Eğitim durumu"), new("medeni", "Medeni durumu"), new("cocuk", "Çocuk Sayısı"),
        new("adres", "Ev Adresi"), new("tel", "Tel No"), new("meslek", "Mesleği"), new("yaptigi_is", "Yaptığı iş"),
    ];

    public static readonly FormField[][] PastJobs =
    [
        .. Enumerable.Range(1, 3).Select(i => new FormField[] { new($"once{i}_iskolu", "İşkolu"), new($"once{i}_is", "Yaptığı iş"), new($"once{i}_tarih", "Giriş-çıkış tarihi") }),
    ];

    public static readonly FormField[] Background = [new("kan_grubu", "Kan grubu"), new("kronik", "Konjenital/kronik hastalık")];

    public static readonly FormField[] Vaccines =
    [
        new("asi_tetanoz1", "Tetanoz 1", FieldKind.HaveNot), new("asi_tetanoz2", "Tetanoz 2", FieldKind.HaveNot), new("asi_tetanoz3", "Tetanoz 3", FieldKind.HaveNot),
        new("asi_hepatit", "Hepatit", FieldKind.HaveNot), new("asi_grip", "Grip", FieldKind.HaveNot), new("asi_tetanoz_per", "Tetanoz Per.", FieldKind.HaveNot),
    ];

    public static readonly FormField[] Family = [new("soy_anne", "Anne"), new("soy_baba", "Baba"), new("soy_kardes", "Kardeş"), new("soy_cocuk", "Çocuk")];

    public const string ComplaintsTitle = "1. Aşağıdaki yakınmalardan herhangi birini yaşadınız mı?";
    public static readonly FormField[] Complaints =
    [
        Ask("an_balgam", "Balgamlı öksürük"), Ask("an_nefes", "Nefes darlığı"), Ask("an_gogus", "Göğüs ağrısı"), Ask("an_carpinti", "Çarpıntı"),
        Ask("an_sirt", "Sırt ağrısı"), Ask("an_ishal", "İshal veya kabızlık"), Ask("an_eklem", "Eklemlerde ağrı"), Ask("an_diger1", "Diğer (Belirtiniz)"),
    ];

    public const string DiseasesTitle = "2. Aşağıdaki hastalıklardan herhangi biri için teşhis konuldu mu?";
    public static readonly FormField[] Diseases =
    [
        Ask("an_kalp", "Kalp hastalığı"), Ask("an_seker", "Şeker hastalığı"), Ask("an_bobrek", "Böbrek rahatsızlığı"), Ask("an_sarilik", "Sarılık"),
        Ask("an_ulser", "Mide veya oniki parmak ülseri"), Ask("an_isitme", "İşitme kaybı"), Ask("an_gorme", "Görme bozukluğu"),
        Ask("an_sinir", "Sinir sistemi hastalığı"), Ask("an_deri", "Deri hastalığı"), Ask("an_besin", "Besin zehirlenmesi"), Ask("an_diger2", "Diğer (Belirtiniz)"),
    ];

    public static readonly FormField[] Questions =
    [
        Ask("an_hastane", "3. Hastanede yattınız mı?"), Ask("an_ameliyat", "4. Ameliyat oldunuz mu?"), Ask("an_kaza", "5. İş kazası geçirdiniz mi?"),
        Ask("an_meslek", "6. Meslek hastalıkları şüphesi ile ilgili tetkik veya muayeneye tabi tutuldunuz mu?"), Ask("an_maluliyet", "7. Maluliyet aldınız mı?"),
        Ask("an_tedavi", "8. Şu anda herhangi bir tedavi görüyor musunuz?"), Ask(Smoking, "9. Sigara içiyor musunuz?"), Ask(Alcohol, "10. Alkol alıyor musunuz?"),
    ];

    /// <summary>Basılı formdaki noktalı yerler: sigarayı bırakmış ya da içiyor; alkol aynı.</summary>
    public static readonly FormField[] SmokingQuit = [new("sigara_birakma", "ay/yıl önce"), new("sigara_sure", "ay/yıl içmiş"), new("sigara_miktar", "adet/gün içmiş")];
    public static readonly FormField[] SmokingNow = [new("sigara_yil", "yıldır"), new("sigara_adet", "adet/gün")];
    public static readonly FormField[] AlcoholQuit = [new("alkol_birakma", "yıl önce"), new("alkol_sure", "yıl içmiş"), new("alkol_siklik_once", "sıklıkla içmiş")];
    public static readonly FormField[] AlcoholNow = [new("alkol_yil", "yıldır"), new("alkol_siklik", "sıklıkla")];

    public static readonly FormField[] Physical =
    [
        new("fm_deri", "- Deri"), new("fm_goz", "- Göz"), new("fm_duyu", "a) Duyu organları"), new("fm_kbb", "- Kulak-Burun-Boğaz"),
        new("fm_kardiyo", "b) Kardiyovasküler sistem muayenesi"), new("fm_solunum", "c) Solunum sistemi muayenesi"), new("fm_sindirim", "d) Sindirim sistemi muayenesi"),
        new("fm_urogenital", "e) Ürogenital sistem muayenesi"), new("fm_kas", "f) Kas-iskelet sistemi muayenesi"), new("fm_noroloji", "g) Nörolojik muayene"),
        new("fm_psikiyatri", "ğ) Psikiyatrik muayene"), new("fm_diger", "h) Diğer"),
    ];

    public static readonly FormField[] Vitals = [new("fm_ta", "-TA"), new("fm_nb", "-Nb"), new(Height, "-Boy:"), new(Weight, "-Kilo:"), new(Bmi, "-BMI:")];

    public static readonly FormField[] Lab =
    [
        new("lab_biyolojik", "a) Biyolojik analizler"), new("lab_kan", "- Kan"), new("lab_idrar", "- İdrar"), new(Xray, "b) Radyolojik analizler"),
        new("lab_fizyolojik", "c) Fizyolojik analizler"), new(Audiometry, "- Odyometre"), new("lab_sft", "- SFT"), new("lab_psikolojik", "d) Psikolojik testler"),
        new("lab_diger", "e) Diğer"),
    ];

    private static FormField Ask(string key, string label) => new(key, label, FieldKind.YesNo);

    public static IEnumerable<FormField> Answers => [.. Complaints, .. Diseases, .. Questions];

    /// <summary>Formda yazılabilen bütün anahtarlar; başkası saklanmaz.</summary>
    public static readonly IReadOnlySet<string> Keys = new HashSet<string>(
    [
        .. Workplace.Select(f => f.Key), .. Personal.Select(f => f.Key), .. PastJobs.SelectMany(r => r).Select(f => f.Key), .. Background.Select(f => f.Key),
        .. Vaccines.Select(f => f.Key), .. Family.Select(f => f.Key), .. Answers.SelectMany(f => new[] { f.Key, f.NoteKey }),
        .. new[] { SmokingQuit, SmokingNow, AlcoholQuit, AlcoholNow, Physical, Vitals, Lab }.SelectMany(g => g).Select(f => f.Key),
        Doctor, FitFor, FitIf, Conditions,
    ]);

    /// <summary>Kişinin bir önceki formundan yeni forma geçenler: kimlik, özgeçmiş, aşılar, soygeçmiş.</summary>
    public static readonly string[] PersonalKeys =
    [
        .. Personal.Select(f => f.Key), .. PastJobs.SelectMany(r => r).Select(f => f.Key), .. Background.Select(f => f.Key), .. Vaccines.Select(f => f.Key),
        .. Family.Select(f => f.Key),
    ];

    /// <summary>Herkesin son formundan yeni forma geçenler: işyeri ve hekim.</summary>
    public static readonly string[] SharedKeys = [.. Workplace.Select(f => f.Key), Doctor];

    /// <summary>Muayene yapılmış mı: anamnezde bir yanıt ya da fizik muayenede bir bulgu var mı? Yalnız kişisel bilgi girilen form kontrol sayılmaz.</summary>
    public static bool HasFindings(IReadOnlyDictionary<string, string> values) =>
        Answers.Select(f => f.Key).Concat(Physical.Select(f => f.Key)).Concat(Vitals.Select(f => f.Key)).Any(k => values.TryGetValue(k, out var v) && v.Trim().Length > 0);

    /// <summary>Boy (cm) ve kilodan beden kitle indeksi; biri okunamazsa boş.</summary>
    public static string BodyMassIndex(string height, string weight)
    {
        static double? Read(string text) => double.TryParse(text.Replace(',', '.').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
        if (Read(height) is not { } cm || Read(weight) is not { } kg) return "";
        var meters = cm > 3 ? cm / 100 : cm;
        var bmi = kg / (meters * meters);
        return bmi is > 5 and < 100 ? bmi.ToString("0.#", TurkishText.Culture) : "";
    }
}
