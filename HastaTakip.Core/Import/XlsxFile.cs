using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace HastaTakip.Core.Import;

/// <summary>Bir sayfanın dolu hücreleri: satır numarası → sütun harfi → değer. Tarihler Excel'in gün sayısıdır.</summary>
public sealed record XlsxSheet(string Name, IReadOnlyList<(int Row, IReadOnlyDictionary<string, string> Cells)> Rows);

/// <summary>Excel dosyasını (.xlsx) yalnız okur; bilgisayarda Excel kurulu olması gerekmez. Dosya Excel'de açıkken de okunur.</summary>
public static class XlsxFile
{
    private const long MaxPart = 100_000_000;

    public static IReadOnlyList<XlsxSheet> Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            var strings = Load(zip, "xl/sharedStrings.xml")?.Root!.Elements().Where(e => e.Name.LocalName == "si").Select(Text).ToList() ?? [];
            var book = Load(zip, "xl/workbook.xml") ?? throw new InvalidDataException();
            var targets = Load(zip, "xl/_rels/workbook.xml.rels")!.Root!.Elements().ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Target")!);
            var sheets = new List<XlsxSheet>();
            foreach (var sheet in book.Descendants().Where(e => e.Name.LocalName == "sheet"))
            {
                var target = targets[sheet.Attributes().First(a => a.Name.LocalName == "id").Value];
                if (Load(zip, target.StartsWith('/') ? target[1..] : "xl/" + target) is not { } xml) continue;
                sheets.Add(new((string)sheet.Attribute("name")!, ReadRows(xml, strings)));
            }
            return sheets;
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or KeyNotFoundException or NullReferenceException
            or FormatException or ArgumentException or InvalidOperationException or OverflowException)
        {
            throw new UserException("Bu dosya okunamadı. Excel'de açıp .xlsx olarak kaydedin, sonra yeniden deneyin.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserException($"Dosya açılamadı: {e.Message}"); }
    }

    private static List<(int, IReadOnlyDictionary<string, string>)> ReadRows(XDocument xml, List<string> strings)
    {
        var rows = new List<(int, IReadOnlyDictionary<string, string>)>();
        foreach (var row in xml.Descendants().Where(e => e.Name.LocalName == "row"))
        {
            var cells = new Dictionary<string, string>();
            foreach (var cell in row.Elements().Where(e => e.Name.LocalName == "c"))
            {
                var raw = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? "";
                var value = (string?)cell.Attribute("t") switch
                {
                    "s" => strings[int.Parse(raw, CultureInfo.InvariantCulture)],
                    "inlineStr" => Text(cell),
                    "e" => "", // formül hatası
                    _ => raw,
                };
                value = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (value.Length > 0) cells[((string)cell.Attribute("r")!).TrimEnd("0123456789".ToCharArray())] = value;
            }
            if (cells.Count > 0) rows.Add(((int)row.Attribute("r")!, cells));
        }
        return rows;
    }

    private static string Text(XElement element) =>
        string.Concat(element.Descendants().Where(e => e.Name.LocalName == "t" && e.Parent!.Name.LocalName != "rPh").Select(e => e.Value));

    private static XDocument? Load(ZipArchive zip, string name)
    {
        if (zip.GetEntry(name) is not { } entry) return null;
        if (entry.Length > MaxPart) throw new InvalidDataException();
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }
}
