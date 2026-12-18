using System.IO.Compression;
using System.Security;
using System.Text;

namespace SaksAppWeb.Tests;

/// <summary>Builds minimal .xlsx files in memory for tests (neutral placeholder content only).</summary>
public static class TestXlsx
{
    /// <summary>A cell: text, number, or a number with the date style.</summary>
    public abstract record Cell;
    public sealed record Str(string Value) : Cell;
    public sealed record Num(double Value) : Cell;
    public sealed record Date(double Serial) : Cell;

    public static byte[] Build(string sheetName, IReadOnlyList<IReadOnlyList<Cell?>> rows, bool inlineStrings = false)
    {
        var shared = new List<string>();
        var sb = new StringBuilder("<?xml version=\"1.0\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
        for (var r = 0; r < rows.Count; r++)
        {
            sb.Append($"<row r=\"{r + 1}\">");
            for (var c = 0; c < rows[r].Count; c++)
            {
                var cell = rows[r][c];
                if (cell is null) continue;
                var reference = $"{(char)('A' + c)}{r + 1}";
                switch (cell)
                {
                    case Str s when inlineStrings:
                        sb.Append($"<c r=\"{reference}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(s.Value)}</t></is></c>");
                        break;
                    case Str s:
                        shared.Add(s.Value);
                        sb.Append($"<c r=\"{reference}\" t=\"s\"><v>{shared.Count - 1}</v></c>");
                        break;
                    case Num n:
                        sb.Append($"<c r=\"{reference}\"><v>{n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}</v></c>");
                        break;
                    case Date d:
                        sb.Append($"<c r=\"{reference}\" s=\"1\"><v>{d.Serial.ToString(System.Globalization.CultureInfo.InvariantCulture)}</v></c>");
                        break;
                }
            }
            sb.Append("</row>");
        }
        sb.Append("</sheetData></worksheet>");

        var strings = "<?xml version=\"1.0\"?><sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
            + string.Concat(shared.Select(s => $"<si><t>{SecurityElement.Escape(s)}</t></si>")) + "</sst>";

        const string styles = "<?xml version=\"1.0\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
            + "<cellXfs count=\"2\"><xf numFmtId=\"0\"/><xf numFmtId=\"14\"/></cellXfs></styleSheet>";

        var workbook = "<?xml version=\"1.0\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" "
            + "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>"
            + $"<sheet name=\"{SecurityElement.Escape(sheetName)}\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>";
        const string rels = "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rId1\" Type=\"worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>";

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string content)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(content);
            }
            Add("xl/workbook.xml", workbook);
            Add("xl/_rels/workbook.xml.rels", rels);
            Add("xl/worksheets/sheet1.xml", sb.ToString());
            Add("xl/sharedStrings.xml", strings);
            Add("xl/styles.xml", styles);
        }
        return ms.ToArray();
    }

    /// <summary>The review sheet's header row, in the same wording as the real file.</summary>
    public static readonly string[] ReviewHeader =
    [
        "Id", "Category", "Område", "Anlegg", "Kategori",
        "Løsninger som bør vurderes (gjelder avvik; bør etterhvert referere til vedlikeholdsplan)",
        "Tiltak (Gjelder avvik.) eller avvik (gjelder tiltak)",
        "Fullstending løst pr. idag? (Gjelder avvik.)",
        "Fullstendig løst dato (Gjelder avvik.)",
    ];

    /// <summary>One review row; null cells stay empty. Id is written as a number ("12.0" style in real files).</summary>
    public static IReadOnlyList<Cell?> ReviewRow(int id, string category, string? area = null, string? facility = null, string? kategori = null,
        string? proposed = null, string? paired = null, string? status = null, Cell? closed = null) =>
    [
        new Num(id), new Str(category),
        area is null ? null : new Str(area), facility is null ? null : new Str(facility), kategori is null ? null : new Str(kategori),
        proposed is null ? null : new Str(proposed), paired is null ? null : new Str(paired),
        status is null ? null : new Str(status), closed,
    ];

    public static IReadOnlyList<Cell?> Header() => ReviewHeader.Select(h => (Cell?)new Str(h)).ToList();

    public static byte[] ReviewBook(params IReadOnlyList<Cell?>[] rows) =>
        Build("1 Avviksregister", new[] { Header() }.Concat(rows).ToList());

    // --- The plan workbook ---------------------------------------------------------------------------------

    public static readonly string[] PlanHeader =
    [
        "ID", "Område", "Anlegg", "Tiltak", "Tiltakstype", "Utføres av", "Trigger", "Må utføres etter", "Mulig allerede dekket av",
        "Kommentar", "Foreslått leverandør", "Sist utført (år)", "Intervall (år)", "Neste år", "Kostnad per gang (tusen kr, 2026)",
        "Kostnadsgrunnlag", "Prioritet (1–4)", "Risiko-ref", "Avvik-ref", "Historikk (rad)", "TBD – se Dokumentasjon",
    ];

    /// <summary>One plan row; numbers are written as number cells like in the real file.</summary>
    public static IReadOnlyList<Cell?> PlanRow(string code, string title = "Eksempeltiltak", string? area = "Kjeller", string? facility = "Anlegg A",
        string? type = "Kontroll", string? by = "Leverandør", string? trigger = "Årshjul: Fast", string? dependsOn = null, string? covered = null,
        string? comment = null, string? supplier = null, double? last = null, double? interval = null, double? next = null, double? cost = null,
        string? basis = null, double? priority = 3, string? risk = null, string? events = null)
    {
        Cell? S(string? v) => v is null ? null : new Str(v);
        Cell? N(double? v) => v is null ? null : new Num(v.Value);
        return [S(code), S(area), S(facility), S(title), S(type), S(by), S(trigger), S(dependsOn), S(covered), S(comment), S(supplier),
            N(last), N(interval), N(next), N(cost), S(basis), N(priority), S(risk), S(events), null, null];
    }

    public static byte[] PlanBook(params IReadOnlyList<Cell?>[] rows) =>
        Build("Vedlikeholdsplan", new[] { (IReadOnlyList<Cell?>)PlanHeader.Select(h => (Cell?)new Str(h)).ToList() }.Concat(rows).ToList());

    // --- The risk register ---------------------------------------------------------------------------------

    public static readonly string[] RiskHeader =
    [
        "ID", "Område", "Anlegg", "Hendelse/risiko", "Kategori", "Eksisterende barrierer/tiltak", "Dokumentasjon", "Sannsynlighet (1-3)",
        "Konsekvens (1-3)", "Risikoscore", "Prioritet", "Tiltak som skal vurderes.\nNB: eksempel", "Ansvarlig", "Frist", "Status",
        "Kilde/henvisning", "Sist vurdert", "Kommentar", "Endring (forslag)", "Begrunnelse (forslag)",
    ];

    public static IReadOnlyList<Cell?> RiskRow(string code, string title = "Eksempelrisiko", string? area = "Kjeller", string? category = "Brann",
        double? probability = 2, double? consequence = 3, string? status = "Åpen", string? change = null, string? lastAssessed = null, string? comment = null)
    {
        Cell? S(string? v) => v is null ? null : new Str(v);
        Cell? N(double? v) => v is null ? null : new Num(v.Value);
        return [S(code), S(area), S("Elektrisk"), S(title), S(category), S("Informasjon til beboere"), null, N(probability), N(consequence), null, null,
            S("Kontrollregime"), S("Styret"), null, S(status), S("Kapittel 3"), S(lastAssessed), S(comment), S(change), null];
    }

    public static byte[] RiskBook(params IReadOnlyList<Cell?>[] rows) =>
        Build("2 Risiko", new[] { (IReadOnlyList<Cell?>)RiskHeader.Select(h => (Cell?)new Str(h)).ToList() }.Concat(rows).ToList());
}
