using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SaksAppWeb.Services;

public class XlsxException : Exception
{
    public XlsxException(string message) : base(message) { }
}

/// <summary>A cell as stored in the file: its text, the number if it is one, and whether its format is a date.</summary>
public sealed record XlsxCell(string Text, double? Number, bool IsDate);

public sealed class XlsxRow
{
    public int RowNumber { get; init; }
    public Dictionary<int, XlsxCell> Cells { get; } = new();
}

public sealed class XlsxSheet
{
    public string Name { get; init; } = "";
    public bool Date1904 { get; init; }
    public List<XlsxRow> Rows { get; } = new();

    public DateTime ToDate(double serial) => DateTime.FromOADate(Date1904 ? serial + 1462 : serial);
}

/// <summary>
/// Minimal read-only .xlsx reader (values only) on the framework's zip and XML support, so no spreadsheet
/// library is needed. Input is untrusted: entry sizes are capped, DTDs are refused, nothing is written to disk.
/// </summary>
public static class XlsxReader
{
    public const long MaxEntryBytes = 20L * 1024 * 1024;

    private static readonly XNamespace M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static IReadOnlyList<string> SheetNames(Stream xlsx)
    {
        using var zip = Open(xlsx);
        return Workbook(zip).sheets.Select(s => s.Name).ToList();
    }

    public static XlsxSheet ReadSheet(Stream xlsx, string sheetName)
    {
        using var zip = Open(xlsx);
        var (sheets, date1904) = Workbook(zip);
        var sheet = sheets.FirstOrDefault(s => string.Equals(s.Name, sheetName, StringComparison.OrdinalIgnoreCase));
        if (sheet.Name is null)
            throw new XlsxException($"Fant ikke arket «{sheetName}». Arkene i filen: {string.Join(", ", sheets.Select(s => "«" + s.Name + "»"))}.");

        var strings = SharedStrings(zip);
        var dateStyles = DateStyles(zip);
        var root = Load(zip, sheet.Path);

        var result = new XlsxSheet { Name = sheet.Name, Date1904 = date1904 };
        var rowNumber = 0;
        foreach (var rowEl in root.Descendants(M + "row"))
        {
            rowNumber = (int?)rowEl.Attribute("r") ?? rowNumber + 1;
            var row = new XlsxRow { RowNumber = rowNumber };
            var nextCol = 1;
            foreach (var c in rowEl.Elements(M + "c"))
            {
                var col = ColumnIndex((string?)c.Attribute("r")) ?? nextCol;
                nextCol = col + 1;
                var cell = ReadCell(c, strings, dateStyles);
                if (cell is not null) row.Cells[col] = cell;
            }
            if (row.Cells.Count > 0) result.Rows.Add(row);
        }
        return result;
    }

    private static XlsxCell? ReadCell(XElement c, List<string> strings, HashSet<int> dateStyles)
    {
        var type = (string?)c.Attribute("t");
        var v = (string?)c.Element(M + "v");
        string? text = type switch
        {
            "s" => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < strings.Count ? strings[i] : null,
            "inlineStr" => string.Concat(c.Element(M + "is")?.Descendants(M + "t").Select(t => t.Value) ?? []),
            "b" => v == "1" ? "TRUE" : "FALSE",
            _ => v,
        };
        if (string.IsNullOrWhiteSpace(text)) return null;

        double? number = null;
        if (type is null or "n" && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
            number = n;

        var style = (int?)c.Attribute("s");
        var isDate = number is not null && style is { } st && dateStyles.Contains(st);
        return new XlsxCell(text, number, isDate);
    }

    // --- package plumbing ---------------------------------------------------------------------------------

    private static ZipArchive Open(Stream xlsx)
    {
        try { return new ZipArchive(xlsx, ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException) { throw new XlsxException("Filen er ikke en gyldig .xlsx-fil."); }
    }

    private static XElement Load(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path) ?? throw new XlsxException($"Filen mangler «{path}» og er ikke en gyldig .xlsx-fil.");
        using var raw = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = raw.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > MaxEntryBytes) throw new XlsxException("Filen er for stor til å leses.");
            buffer.Write(chunk, 0, read);
        }
        buffer.Position = 0;

        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        try
        {
            using var xml = XmlReader.Create(buffer, settings);
            return XDocument.Load(xml).Root ?? throw new XlsxException("Tom XML-del i filen.");
        }
        catch (XmlException) { throw new XlsxException("Filen er ikke en gyldig .xlsx-fil."); }
    }

    private static (List<(string Name, string Path)> sheets, bool date1904) Workbook(ZipArchive zip)
    {
        var wb = Load(zip, "xl/workbook.xml");
        var rels = Load(zip, "xl/_rels/workbook.xml.rels").Elements(PkgRel + "Relationship")
            .ToDictionary(r => (string)r.Attribute("Id")!, r => (string)r.Attribute("Target")!);

        var sheets = new List<(string, string)>();
        foreach (var s in wb.Element(M + "sheets")?.Elements(M + "sheet") ?? [])
        {
            var id = (string?)s.Attribute(R + "id");
            if (id is null || !rels.TryGetValue(id, out var target)) continue;
            var path = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
            sheets.Add(((string)s.Attribute("name")!, path));
        }
        var date1904 = (bool?)wb.Element(M + "workbookPr")?.Attribute("date1904") ?? false;
        return (sheets, date1904);
    }

    private static List<string> SharedStrings(ZipArchive zip)
    {
        if (zip.GetEntry("xl/sharedStrings.xml") is null) return new();
        // Text runs only; phonetic hints (rPh) are not part of the value.
        return Load(zip, "xl/sharedStrings.xml").Elements(M + "si")
            .Select(si => string.Concat(si.Elements(M + "t").Concat(si.Elements(M + "r").Elements(M + "t")).Select(t => t.Value)))
            .ToList();
    }

    private static readonly int[] BuiltInDateFormats =
        [.. Enumerable.Range(14, 9), .. Enumerable.Range(27, 10), 45, 46, 47, .. Enumerable.Range(50, 9)];

    /// <summary>Indexes of cell styles (cellXfs) whose number format is a date or time.</summary>
    private static HashSet<int> DateStyles(ZipArchive zip)
    {
        var result = new HashSet<int>();
        if (zip.GetEntry("xl/styles.xml") is null) return result;
        var styles = Load(zip, "xl/styles.xml");

        var custom = (styles.Element(M + "numFmts")?.Elements(M + "numFmt") ?? [])
            .ToDictionary(n => (int)n.Attribute("numFmtId")!, n => (string)n.Attribute("formatCode")!);

        var index = 0;
        foreach (var xf in styles.Element(M + "cellXfs")?.Elements(M + "xf") ?? [])
        {
            var id = (int?)xf.Attribute("numFmtId") ?? 0;
            if (BuiltInDateFormats.Contains(id) || (custom.TryGetValue(id, out var code) && LooksLikeDateFormat(code)))
                result.Add(index);
            index++;
        }
        return result;
    }

    private static bool LooksLikeDateFormat(string code)
    {
        var stripped = Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.|_.", "");
        return stripped.IndexOfAny(['d', 'D', 'm', 'M', 'y', 'Y', 'h', 'H', 's', 'S']) >= 0;
    }

    private static int? ColumnIndex(string? cellRef)
    {
        if (string.IsNullOrEmpty(cellRef)) return null;
        var n = 0;
        foreach (var ch in cellRef)
        {
            if (!char.IsLetter(ch)) break;
            n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return n == 0 ? null : n;
    }
}
