using CommunityToolkit.Mvvm.ComponentModel;
using HastaTakip.Core;

namespace HastaTakip.Desktop.ViewModels;

/// <summary>Zil kutusunda bir bildirimin satırı (İTTS'teki gibi): başlık, kişi, tarih; okunmamışta nokta ve kalın başlık.</summary>
public sealed partial class NoticeRow(Notice notice) : ObservableObject
{
    public Notice Notice { get; } = notice;
    public string Key => Notice.Key;
    public bool IsOverdue => Notice.Kind == NoticeKind.Overdue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadGlyph), nameof(ReadTip))]
    private bool _isRead = notice.IsRead;

    /// <summary>"Muayene gecikti", "İşitme testi yaklaşıyor".</summary>
    public string Title => $"{Labels.Of(Notice.Type)} {(IsOverdue ? "gecikti" : "yaklaşıyor")}";

    /// <summary>"Ali Örnek  ·  Montaj".</summary>
    public string Line => $"{Notice.Name}  ·  {Notice.Department}";

    /// <summary>"Sonraki 12.12.2026  ·  3 gün geçti".</summary>
    public string Meta => $"Sonraki {ExamCell.Text(Notice.Next)}  ·  " + Notice.DaysLeft switch
    {
        < 0 => $"{-Notice.DaysLeft} gün geçti",
        0 => "bugün",
        var left => $"{left} gün kaldı",
    };

    /// <summary>Okunmamışta "okundu" (tik), okunmuşta "okunmadı" (zarf).</summary>
    public string ReadGlyph => IsRead ? "" : "";
    public string ReadTip => IsRead ? "Okunmadı işaretle" : "Okundu işaretle";
}
