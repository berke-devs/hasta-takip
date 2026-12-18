namespace HastaTakip.Core;

public enum AppointmentState
{
    Waiting = 1,
    Came = 2,
    Missed = 3,
    Cancelled = 4,
    /// <summary>O gün izinli.</summary>
    OnLeave = 5,
    /// <summary>O gün raporlu.</summary>
    SickLeave = 6,
    /// <summary>Hastaneye sevk edildi.</summary>
    Referred = 7,
}

/// <summary>Telefonla ya da yüz yüze verilen randevu.</summary>
public sealed record Appointment
{
    public long Id { get; init; }
    /// <summary>Boşsa kişi çalışan listesinde yok (işe yeni girecek biri gibi); adı <see cref="Name"/>'e yazılmıştır.</summary>
    public long? EmployeeId { get; init; }
    /// <summary>Çalışanda kartın bugünkü adı okunur.</summary>
    public string Name { get; init; } = "";
    public string Department { get; init; } = "";
    public DateOnly Day { get; init; }
    public TimeOnly Time { get; init; }
    public string Reason { get; init; } = "";
    public string Phone { get; init; } = "";
    public string Note { get; init; } = "";
    public AppointmentState State { get; init; } = AppointmentState.Waiting;
    public string CreatedBy { get; init; } = "";
    /// <summary>Kaydın kaçıncı hâli: başkası arada değiştirdiyse kayıt reddedilir.</summary>
    public int Version { get; init; }
}

/// <summary>Çalışan şu an izinli, raporlu ya da sevkli.</summary>
public sealed record Absence(long EmployeeId, AppointmentState State, DateOnly Since, string CreatedBy);

public static class AppointmentRules
{
    public static bool IsAbsence(AppointmentState state) => state is AppointmentState.OnLeave or AppointmentState.SickLeave or AppointmentState.Referred;

    public static readonly string[] Reasons =
        ["Periyodik muayene", "İşe giriş muayenesi", "Akciğer grafisi", "Görme muayenesi", "İşitme testi", "Şikâyet / rahatsızlık", "İşe dönüş", "Diğer"];

    /// <summary>Randevudan bu kadar önce ekranda haber verilir.</summary>
    public static readonly TimeSpan Ahead = TimeSpan.FromMinutes(10);

    public static string Of(AppointmentState state) => state switch
    {
        AppointmentState.Came => "Geldi",
        AppointmentState.Missed => "Gelmedi",
        AppointmentState.Cancelled => "İptal",
        AppointmentState.OnLeave => "İzinli",
        AppointmentState.SickLeave => "Raporlu",
        AppointmentState.Referred => "Sevkli",
        _ => "Bekliyor",
    };

    /// <summary>
    /// Yeniden aranacaklar: gelmedi, izinli ya da raporlu denenler ve günü geçtiği hâlde işaretlenmeyenler. Aynı kişiye sonradan randevu verildiyse ya da kişi sonra
    /// geldiyse listeden çıkar.
    /// </summary>
    public static IReadOnlyList<Appointment> ToCall(IReadOnlyList<Appointment> all, DateOnly today) =>
        [.. all.Where(a => a.State is AppointmentState.Missed or AppointmentState.OnLeave or AppointmentState.SickLeave || (a.State == AppointmentState.Waiting && a.Day < today))
            .Where(a => !all.Any(b => b.Id != a.Id && SamePerson(a, b) && b.State != AppointmentState.Cancelled && (b.Day, b.Time, b.Id).CompareTo((a.Day, a.Time, a.Id)) > 0))
            .OrderByDescending(a => a.Day).ThenBy(a => a.Time)];

    public static bool SamePerson(Appointment a, Appointment b) => a.EmployeeId is { } id ? b.EmployeeId == id
        : b.EmployeeId is null && TurkishText.Comparer.Compare(a.Name, b.Name) == 0;
}
