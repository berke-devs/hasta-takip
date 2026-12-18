using System.IO.Compression;
using System.Text;
using System.Xml;
using HastaTakip.Core;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop;

/// <summary>
/// Takip listesini Excel dosyasına (.xlsx) yazar; bilgisayarda Excel kurulu olması gerekmez. Tarihler gerçek tarih hücresidir (sıralanır,
/// süzülür); geciken sonraki tarih kırmızı, yaklaşan turuncu. İlk satır başlık: donuk ve süzgeçli. Kimlik no ve açıklama yalnız sağlık
/// personeli ve yöneticinin dosyasında.
/// </summary>
public static class ListExcel
{
    private const int Header = 1, Date = 2, Late = 3, Soon = 4, Missing = 5, Gray = 6;

    public static Task Write(string path, IReadOnlyList<EmployeeRow> rows, DateOnly today, bool canWrite)
    {
        var columns = new List<(string Title, double Width, Func<EmployeeRow, string> Cell)>
        {
            ("Ad soyad", 24, r => Text(r.Name)),
            ("Bölüm", 20, r => Text(r.Department)),
            ("Yaka", 11, r => Text(Labels.Of(r.Employee.Collar))),
        };
        if (canWrite) columns.Add(("Kimlik no", 15, r => Text(r.Employee.NationalId)));
        columns.Add(("Durum", 24, r => Text(Flags(r.Employee))));
        columns.Add(("İşe giriş", 12, r => DateCell(r.Employee.HireDate, Date)));
        foreach (var type in Labels.ExamTypes)
        {
            columns.Add(($"{Labels.Of(type)} – son yapılan", 14, r => DateCell(r.Status[type].Last, Date)));
            columns.Add(($"{Labels.Of(type)} – sonraki", 14, r => Next(r.Status[type])));
        }
        if (canWrite) columns.Add(("Açıklama", 50, r => Text(string.Join(" · ", r.Employee.Note.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))));

        var last = Column(columns.Count) + (rows.Count + 1);
        var sheet = new StringBuilder();
        sheet.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        sheet.Append("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols>""");
        for (var i = 0; i < columns.Count; i++)
            sheet.Append($"""<col min="{i + 1}" max="{i + 1}" width="{columns[i].Width.ToString(System.Globalization.CultureInfo.InvariantCulture)}" customWidth="1"/>""");
        sheet.Append("</cols><sheetData><row r=\"1\">");
        for (var j = 0; j < columns.Count; j++) sheet.Append(At(Text(columns[j].Title, Header), j, 1));
        sheet.Append("</row>");
        for (var i = 0; i < rows.Count; i++)
        {
            sheet.Append($"<row r=\"{i + 2}\">");
            for (var j = 0; j < columns.Count; j++) sheet.Append(At(columns[j].Cell(rows[i]), j, i + 2));
            sheet.Append("</row>");
        }
        sheet.Append($"</sheetData><autoFilter ref=\"A1:{last}\"/></worksheet>");

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        void Part(string name, string xml)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
            writer.Write(xml);
        }
        Part("[Content_Types].xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>
            """);
        Part("_rels/.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
            """);
        Part("xl/workbook.xml",
            $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Takip listesi" sheetId="1" r:id="rId1"/></sheets><definedNames><definedName name="_xlnm._FilterDatabase" localSheetId="0" hidden="1">'Takip listesi'!$A$1:${Column(columns.Count)}${rows.Count + 1}</definedName></definedNames></workbook>
            """);
        Part("xl/_rels/workbook.xml.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>
            """);
        Part("xl/worksheets/sheet1.xml", sheet.ToString());
        // Biçimler: 0 düz, 1 başlık, 2 tarih, 3 geciken tarih, 4 yaklaşan tarih, 5 yapılmadı/istendi, 6 gerekmiyor.
        Part("xl/styles.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><numFmts count="1"><numFmt numFmtId="164" formatCode="dd.mm.yyyy"/></numFmts><fonts count="6"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><color rgb="FF3A0621"/><name val="Calibri"/></font><font><b/><sz val="11"/><color rgb="FFB3201C"/><name val="Calibri"/></font><font><b/><sz val="11"/><color rgb="FFAD5200"/><name val="Calibri"/></font><font><b/><sz val="11"/><color rgb="FF1F4E79"/><name val="Calibri"/></font><font><sz val="11"/><color rgb="FF8A7F86"/><name val="Calibri"/></font></fonts><fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFF3E4EC"/><bgColor indexed="64"/></patternFill></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="7"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf><xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="164" fontId="2" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1"/><xf numFmtId="164" fontId="3" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1"/><xf numFmtId="0" fontId="4" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="0" fontId="5" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>
            """);
        return Task.CompletedTask;
    }

    /// <summary>Hücreye yerini (A2, B2…) yazar; boş hücre hiç yazılmaz.</summary>
    private static string At(string cell, int column, int row) => cell == "<c/>" ? "" : cell.Insert(2, $" r=\"{Column(column + 1)}{row}\"");

    private static string Flags(Employee e) => string.Join(", ", new[]
    {
        e.Active ? "" : "İşten ayrıldı", e.NewHire ? "Yeni giren" : "", e.Disabled ? "Engelli" : "",
        e.WorksAtHeight ? "Yüksekte çalışır" : "", e.VisionCare ? "Görmede dikkat" : "",
    }.Where(x => x.Length > 0));

    /// <summary>Sonraki tarih; tarihi yoksa durumu yazıyla.</summary>
    private static string Next(ExamStatus status) => status switch
    {
        { State: ExamState.NotRequired } => Text("Gerekmiyor", Gray),
        { State: ExamState.Missing } => Text("Yapılmadı", Missing),
        { State: ExamState.Requested } => Text("İstendi" + (status.RequestedOn is { } on ? $" ({ExamCell.Text(on)})" : ""), Missing),
        { Next: null } => Text("Tekrar yok", Gray),
        { State: ExamState.Overdue } => DateCell(status.Next, Late),
        { State: ExamState.Soon } => DateCell(status.Next, Soon),
        _ => DateCell(status.Next, Date),
    };

    private static string DateCell(DateOnly? date, int style) =>
        date is { } d ? $"<c s=\"{style}\"><v>{d.DayNumber - new DateOnly(1899, 12, 30).DayNumber}</v></c>" : "<c/>";

    private static string Text(string value, int style = 0) => value.Length == 0 ? "<c/>"
        : $"<c t=\"inlineStr\"{(style == 0 ? "" : $" s=\"{style}\"")}><is><t xml:space=\"preserve\">{Escape(value)}</t></is></c>";

    /// <summary>XML'de yazılamayan denetim karakterleri atılır, özel işaretler kodlanır.</summary>
    private static string Escape(string text) =>
        new string([.. text.Where(XmlConvert.IsXmlChar)]).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string Column(int number)
    {
        var name = "";
        for (; number > 0; number = (number - 1) / 26) name = (char)('A' + (number - 1) % 26) + name;
        return name;
    }
}
