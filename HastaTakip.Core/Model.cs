namespace HastaTakip.Core;

public enum ExamType { General = 1, ChestXray = 2, Vision = 3, Hearing = 4, WorkAtHeight = 5 }
public enum Gender { Male = 1, Female = 2 }
public enum Collar { Blue = 1, White = 2 }

/// <summary>Yönetici her şeyi, sağlık personeli çalışan ve kontrolleri yazar; izleyici yalnız bakar, TC no ve sağlık notunu görmez.</summary>
public enum Role { Admin = 1, Health = 2, Viewer = 3 }

/// <summary>Requested: dışarıda yapılacak kontrol istendi, sonucu bekleniyor. Sayılar ağdan gittiği için yeni durum sona eklenir.</summary>
public enum ExamState { NotRequired, Ok, Soon, Overdue, Missing, Requested }

public sealed record Department(long Id, string Name, Collar Collar, bool VisionCare, bool Active);

public sealed record Employee
{
    public long Id { get; init; }
    public string FirstName { get; init; } = "";
    public string LastName { get; init; } = "";
    public string NationalId { get; init; } = "";
    public Gender Gender { get; init; }
    public Collar Collar { get; init; }
    public long DepartmentId { get; init; }
    public string DepartmentName { get; init; } = "";
    public bool VisionCare { get; init; }
    public DateOnly? HireDate { get; init; }
    public string Note { get; init; } = "";
    public bool Disabled { get; init; }
    public bool NewHire { get; init; }
    public bool WorksAtHeight { get; init; }
    public bool Active { get; init; } = true;

    /// <summary>Hekimin bu kişiye verdiği kontrol aralıkları (gün). Boş olanda kuraldaki süre geçerlidir. Sağlık bilgisidir: izleyiciye gitmez.</summary>
    public int? GeneralDays { get; init; }
    public int? ChestXrayDays { get; init; }
    public int? VisionDays { get; init; }
    public int? HearingDays { get; init; }
    public int? WorkAtHeightDays { get; init; }

    public int? DaysFor(ExamType type) => type switch
    {
        ExamType.General => GeneralDays,
        ExamType.ChestXray => ChestXrayDays,
        ExamType.Vision => VisionDays,
        ExamType.Hearing => HearingDays,
        _ => WorkAtHeightDays,
    };

    public Employee WithDays(ExamType type, int? days) => type switch
    {
        ExamType.General => this with { GeneralDays = days },
        ExamType.ChestXray => this with { ChestXrayDays = days },
        ExamType.Vision => this with { VisionDays = days },
        ExamType.Hearing => this with { HearingDays = days },
        _ => this with { WorkAtHeightDays = days },
    };

    public string FullName => $"{FirstName} {LastName}";
}

/// <param name="Next">Hekimin süreden ayrı verdiği sonraki tarih; boşsa süreye göre hesaplanır.</param>
/// <param name="Reason">Boşsa periyodik; yoksa <see cref="Labels.ExamReasons"/>'dan biri.</param>
public sealed record ExamRecord(long Id, long EmployeeId, ExamType Type, DateOnly Date, string Note, string CreatedBy, DateTime CreatedAt,
    DateOnly? Next = null, string Reason = "");

/// <param name="LastLogin">Yalnız kullanıcı listesinde dolu gelir.</param>
public sealed record AppUser(long Id, string Username, string FullName, Role Role, bool Active, DateTime? LastLogin = null);

public sealed record AuditEntry(long Id, DateTime At, string User, string Action, string Subject, string Detail);

/// <summary>Bir çalışanın bir kontrolünün bugünkü durumu. Sonraki tarih buradan hesaplanır; hekim ayrı bir tarih verdiyse o geçerlidir.</summary>
/// <param name="RequestedOn">Durum <see cref="ExamState.Requested"/> iken istendiği gün; bilinmiyorsa boş.</param>
public sealed record ExamStatus(ExamType Type, ExamState State, DateOnly? Last, DateOnly? Next, int? DaysLeft,
    DateOnly? RequestedOn = null, string RequestedBy = "");

public sealed record EmployeeStatus(Employee Employee, IReadOnlyList<ExamStatus> Exams)
{
    public ExamStatus this[ExamType type] => Exams[(int)type - 1];
}

public static class Labels
{
    public static readonly ExamType[] ExamTypes = Enum.GetValues<ExamType>();

    /// <summary>Dışarıda yapılan, o yüzden önce istenen kontrol.</summary>
    public const ExamType Outside = ExamType.ChestXray;

    /// <summary>Kontrol ekle'deki "Nedeni": boşu periyodiktir; işe giriş, kartın "Yeni giren" işaretidir.</summary>
    public const string Periodic = "Periyodik";
    public static readonly string[] ExamReasons = ["Yer değişikliği", "İşe dönüş", "Diğer"];

    public static string Of(ExamType type) => type switch
    {
        ExamType.General => "Muayene",
        ExamType.ChestXray => "Akciğer grafisi",
        ExamType.Vision => "Görme muayenesi",
        ExamType.Hearing => "İşitme testi",
        ExamType.WorkAtHeight => "Yüksekte çalışma",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public static string Of(Gender gender) => gender == Gender.Female ? "Kadın" : "Erkek";
    public static string Of(Collar collar) => collar == Collar.Blue ? "Mavi yaka" : "Beyaz yaka";

    public static string Of(Role role) => role switch
    {
        Role.Admin => "Yönetici",
        Role.Health => "Sağlık personeli",
        _ => "İzleyici",
    };
}

/// <summary>Kullanıcıya olduğu gibi gösterilecek hata (eksik alan, yinelenen TC no, yetki).</summary>
public class UserException(string message) : Exception(message);

public sealed class ServerUnreachableException(string message) : UserException(message);
