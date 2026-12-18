using System.Text;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop;

/// <summary>
/// Takip listesinin basılacak hâli: ekranda süzülen satırlar, ekrandaki sırayla, A4 yatay. Geciken kırmızı, yaklaşan turuncu.
/// Açıklama sütunu yalnız sağlık personeli ve yöneticinin çıktısında; kimlik no hiç yazılmaz.
/// </summary>
public static class ListPdf
{
    private const string Style =
        """
        @page { size: A4 landscape; margin: 10mm 10mm 12mm; }
        * { box-sizing: border-box; }
        body { margin: 0; font: 8.5pt/1.3 Arial, Helvetica, sans-serif; color: #231820; }
        h1 { margin: 0; font-size: 14pt; color: #3A0621; }
        .sub { margin: 1mm 0 4mm; color: #594B55; font-size: 9pt; }
        table { width: 100%; border-collapse: collapse; table-layout: fixed; }
        thead { display: table-header-group; }
        th { background: #F3E4EC; color: #3A0621; text-align: left; font-weight: bold; padding: 1.6mm 2mm; border-bottom: 0.8pt solid #B9A6B1; }
        td { padding: 1.4mm 2mm; border-bottom: 0.5pt solid #DDD3D9; vertical-align: top; overflow-wrap: anywhere; }
        tr { page-break-inside: avoid; }
        td small { display: block; color: #594B55; font-size: 7.5pt; }
        td.name b { display: block; }
        td.name small { color: #5E0B36; font-weight: bold; }
        td.late b { color: #B3201C; }
        td.soon b { color: #AD5200; }
        td.missing b, td.waiting b { color: #1F4E79; }
        td.none b { color: #8A7F86; font-weight: normal; }
        td.note { color: #3D3239; }
        .foot { margin-top: 3mm; color: #8A7F86; font-size: 7.5pt; }
        """;

    public static string Render(IReadOnlyList<EmployeeRow> rows, string filter, DateOnly today, bool showNote)
    {
        var html = new StringBuilder();
        html.Append($"<!DOCTYPE html><html lang=\"tr\"><head><meta charset=\"utf-8\"><title>Periyodik kontrol listesi</title><style>{Style}</style></head><body>");
        html.Append("<h1>Periyodik kontrol listesi</h1>");
        html.Append($"<p class=\"sub\">{Encode(filter)} · {rows.Count} kişi · {ExamCell.Text(today)} tarihli</p>");

        html.Append("<table><colgroup>");
        string[] widths = showNote ? ["15%", "13%", "10%", "10%", "10%", "10%", "10%", "22%"] : ["19%", "17%", "13%", "13%", "13%", "12%", "13%"];
        foreach (var width in widths) html.Append($"<col style=\"width:{width}\">");
        html.Append("</colgroup><thead><tr><th>Çalışan</th><th>Bölüm</th><th>Muayene</th><th>Akciğer</th><th>Görme</th><th>İşitme</th><th>Yüksekte</th>");
        if (showNote) html.Append("<th>Açıklama</th>");
        html.Append("</tr></thead><tbody>");
        foreach (var row in rows)
        {
            html.Append($"<tr><td class=\"name\"><b>{Encode(row.Name)}</b>{(row.HasBadge ? $"<small>{Encode(row.Badge)}</small>" : "")}</td>");
            html.Append($"<td>{Encode(row.Department)}<small>{Encode(row.DepartmentDetail)}</small></td>");
            foreach (var cell in new[] { row.General, row.ChestXray, row.Vision, row.Hearing, row.WorkAtHeight }) html.Append(Cell(cell));
            if (showNote) html.Append($"<td class=\"note\">{Encode(row.Employee.Note).Replace("\n", "<br>")}</td>");
            html.Append("</tr>");
        }
        html.Append("</tbody></table>");
        html.Append($"<p class=\"foot\">HastaTakip · Örnek Ambalaj{(showNote ? " · Sağlık bilgisi içerir; yalnız yetkili kişilerle paylaşın." : "")}</p>");
        html.Append("</body></html>");
        return html.ToString();
    }

    private static string Cell(ExamCell cell)
    {
        var state = cell.IsOverdue ? "late" : cell.IsSoon ? "soon" : cell.IsMissing ? "missing" : cell.IsWaiting ? "waiting" : cell.IsNone ? "none" : "";
        return $"<td class=\"{state}\"><b>{Encode(cell.First)}</b>{(cell.HasSecond ? $"<small>{Encode(cell.Second)}</small>" : "")}</td>";
    }

    private static string Encode(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
