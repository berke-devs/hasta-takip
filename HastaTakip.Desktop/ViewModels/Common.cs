using HastaTakip.Core;

namespace HastaTakip.Desktop.ViewModels;

/// <summary>Açılır listenin bir satırı: değeri ve ekranda görünen yazısı.</summary>
public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>Bir kontrolün listede ve kartta görünen hâli: üstte sonraki tarih, altta kaç gün kaldığı ya da geçtiği.</summary>
public sealed class ExamCell
{
    public ExamCell(ExamStatus status)
    {
        Status = status;
        (First, Second) = status switch
        {
            { State: ExamState.NotRequired } => ("Gerekmiyor", ""),
            { State: ExamState.Missing } => ("Yapılmadı", ""),
            { State: ExamState.Requested } => ("İstendi", Text(status.RequestedOn)),
            { Next: null } => ("Yapıldı", Text(status.Last)),
            { DaysLeft: 0 } => (Text(status.Next), "bugün"),
            { DaysLeft: < 0 and var d } => (Text(status.Next), $"{-d} gün geçti"),
            { DaysLeft: var d } => (Text(status.Next), $"{d} gün var"),
        };
        Tip = status.Last is null ? $"{Labels.Of(status.Type)}: kayıt yok"
            : $"{Labels.Of(status.Type)}\nSon yapılan: {Text(status.Last)}" + (status.Next is null ? "" : $"\nSonraki: {Text(status.Next)}");
        if (IsWaiting) Tip += "\nDışarıdan istendi, sonucu bekleniyor";
        SortKey = status.State switch
        {
            ExamState.Missing => 0, // en başta: hiç yapılmamış olan
            ExamState.Requested => 1,
            ExamState.NotRequired => int.MaxValue,
            _ => status.Next?.DayNumber ?? int.MaxValue - 1,
        };
    }

    public ExamStatus Status { get; }
    public string First { get; }
    public string Second { get; }
    public string Tip { get; }
    public int SortKey { get; }
    public bool HasSecond => Second.Length > 0;
    public bool IsOverdue => Status.State == ExamState.Overdue;
    public bool IsSoon => Status.State == ExamState.Soon;
    public bool IsOk => Status.State == ExamState.Ok;
    public bool IsMissing => Status.State == ExamState.Missing;
    public bool IsWaiting => Status.State == ExamState.Requested;
    public bool IsNone => Status.State == ExamState.NotRequired;

    public static string Text(DateOnly? date) => date?.ToString("dd.MM.yyyy", TurkishText.Culture) ?? "";
}

public static class DateExtensions
{
    public static DateOnly? ToDate(this DateTime? value) => value is { } v ? DateOnly.FromDateTime(v) : null;
    public static DateTime? ToTime(this DateOnly? value) => value?.ToDateTime(TimeOnly.MinValue);
}
