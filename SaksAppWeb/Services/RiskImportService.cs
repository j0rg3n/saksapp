using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

public sealed class RiskRow
{
    public int SheetRow { get; init; }
    public string Code { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Category { get; init; }
    public List<string> Areas { get; init; } = new();
    public string? Facility { get; init; }
    public string? Barriers { get; init; }
    public string? Documentation { get; init; }
    public XlsxCell? Probability { get; init; }
    public XlsxCell? Consequence { get; init; }
    public string? Actions { get; init; }
    public string? Responsible { get; init; }
    public DateOnly? Deadline { get; init; }
    public string? DeadlineProblem { get; init; }
    public string? Status { get; init; }
    public string? Source { get; init; }
    public DateOnly? LastAssessed { get; init; }
    public string? LastAssessedProblem { get; init; }
    public string? Comment { get; init; }
    public string? Change { get; init; }
}

public sealed class RiskSheet
{
    public List<RiskRow> Rows { get; } = new();
    public List<string> Problems { get; } = new();
}

/// <summary>Reads the risk sheet («2 Risiko») by header text.</summary>
public static class RiskSheetParser
{
    public const string DefaultSheetName = "2 Risiko";
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "yyyy-MM-dd HH:mm:ss"];

    public static RiskSheet Parse(XlsxSheet sheet)
    {
        var result = new RiskSheet();
        var header = sheet.Rows.FirstOrDefault();
        if (header is null) { result.Problems.Add("Arket er tomt."); return result; }

        int? Find(Func<string, bool> match) =>
            header.Cells.Where(c => match(Regex.Replace(c.Value.Text.Trim(), @"\s+", " "))).Select(c => (int?)c.Key).FirstOrDefault();
        bool Eq(string h, string v) => h.Equals(v, StringComparison.OrdinalIgnoreCase);
        bool Sw(string h, string v) => h.StartsWith(v, StringComparison.OrdinalIgnoreCase);

        var id = Find(h => Eq(h, "ID")); var title = Find(h => Sw(h, "Hendelse")); var category = Find(h => Eq(h, "Kategori"));
        var area = Find(h => Eq(h, "Område")); var facility = Find(h => Eq(h, "Anlegg")); var barriers = Find(h => Sw(h, "Eksisterende barrierer"));
        var doc = Find(h => Sw(h, "Dokumentasjon")); var prob = Find(h => Sw(h, "Sannsynlighet")); var cons = Find(h => Sw(h, "Konsekvens"));
        var actions = Find(h => Sw(h, "Tiltak som skal vurderes")); var resp = Find(h => Eq(h, "Ansvarlig")); var deadline = Find(h => Eq(h, "Frist"));
        var status = Find(h => Eq(h, "Status")); var source = Find(h => Sw(h, "Kilde")); var last = Find(h => Sw(h, "Sist vurdert"));
        var comment = Find(h => Eq(h, "Kommentar")); var change = Find(h => Sw(h, "Endring"));

        void Require(int? c, string name) { if (c is null) result.Problems.Add($"Fant ikke kolonnen «{name}» i arket."); }
        Require(id, "ID"); Require(title, "Hendelse/risiko"); Require(category, "Kategori"); Require(area, "Område"); Require(prob, "Sannsynlighet");
        Require(cons, "Konsekvens"); Require(status, "Status");
        if (result.Problems.Count > 0) return result;

        foreach (var row in sheet.Rows.Skip(1))
        {
            XlsxCell? Cell(int? c) => c is { } i && row.Cells.TryGetValue(i, out var cell) ? cell : null;
            string? Text(int? c) => Cell(c)?.Text.Trim() is { Length: > 0 } t ? t : null;

            var code = Text(id);
            if (code is null || !Regex.IsMatch(code, @"^R-\d+$", RegexOptions.IgnoreCase))
            {
                // Only a row that looks like a risk row is a problem; notes under the table are ignored
                if (Text(title) is not null && (Text(category) ?? Text(area) ?? Text(prob) ?? Text(cons)) is not null) result.Problems.Add($"Rad {row.RowNumber}: «{code ?? "(tom)"}» er ikke en gyldig risiko-ID (forventet R-nnn).");
                continue;
            }
            var (dl, dlProblem) = Date(sheet, Cell(deadline));
            var (la, laProblem) = Date(sheet, Cell(last));
            result.Rows.Add(new RiskRow
            {
                SheetRow = row.RowNumber, Code = code.ToUpperInvariant(), Title = Text(title) ?? "", Category = Text(category),
                Areas = (Text(area) is { } a ? Regex.Split(a, @"[,;|]+") : []).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Facility = Text(facility), Barriers = Text(barriers), Documentation = Text(doc), Probability = Cell(prob), Consequence = Cell(cons),
                Actions = Text(actions), Responsible = Text(resp), Deadline = dl, DeadlineProblem = dlProblem, Status = Text(status), Source = Text(source),
                LastAssessed = la, LastAssessedProblem = laProblem, Comment = Text(comment), Change = Text(change),
            });
        }
        return result;
    }

    private static (DateOnly?, string?) Date(XlsxSheet sheet, XlsxCell? cell)
    {
        var raw = cell?.Text.Trim();
        if (cell is null || string.IsNullOrEmpty(raw)) return (null, null);
        if (cell.IsDate && cell.Number is { } serial) return (DateOnly.FromDateTime(sheet.ToDate(serial)), null);
        if (DateTime.TryParseExact(raw, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return (DateOnly.FromDateTime(dt), null);
        return (null, raw);
    }
}

public sealed class RiskItemPlan
{
    public int SheetRow { get; init; }
    public string Code { get; init; } = "";
    public bool Exists { get; init; }
    public string Title { get; init; } = "";
    public string? CategoryName { get; init; }
    public List<string> AreaNames { get; init; } = new();
    public RiskRow Source { get; init; } = null!;
    public int? Probability { get; init; }
    public int? Consequence { get; init; }
    public string Status { get; init; } = RiskLists.Open;
    public string? Comment { get; init; }
}

public sealed class RiskImportPlan
{
    public int SheetRows { get; set; }
    public List<RiskItemPlan> Items { get; } = new();
    public List<ImportIssue> Issues { get; } = new();
    public List<UnknownValue> UnknownValues { get; } = new();
    public int New => Items.Count(i => !i.Exists);
    public int Existing => Items.Count(i => i.Exists);
    public int PlanLinksToMake { get; set; }
    public bool HasBlocking => Issues.Any(i => i.Severity == ImportSeverity.Blocking);
}

public sealed record RiskImportResult(bool Ok, string? Error, int Created, int Updated, int SkippedExisting, int PlanLinks, int ValuesCreated, List<string> Warnings);

/// <summary>One-time import of the risk register. Dry run first; apply re-plans and runs in one transaction.</summary>
public class RiskImportService
{
    private readonly ApplicationDbContext _db;
    private readonly ClassificationListService _lists;

    public RiskImportService(ApplicationDbContext db, ClassificationListService lists)
    {
        _db = db;
        _lists = lists;
    }

    public async Task<RiskImportPlan> PlanAsync(RiskSheet sheet, CancellationToken ct = default)
    {
        var plan = new RiskImportPlan { SheetRows = sheet.Rows.Count };
        foreach (var p in sheet.Problems) plan.Issues.Add(new(ImportSeverity.Blocking, null, null, p));
        if (sheet.Problems.Count > 0) return plan;

        var dup = sheet.Rows.GroupBy(r => r.Code).Where(g => g.Count() > 1).ToList();
        foreach (var g in dup) plan.Issues.Add(new(ImportSeverity.Blocking, null, null, $"{g.Key} står på flere rader ({string.Join(", ", g.Select(r => r.SheetRow))})."));
        var dupCodes = dup.Select(g => g.Key).ToHashSet();

        var existing = (await _db.RiskItems.AsNoTracking().Select(r => r.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var values = await _db.ClassificationValues.AsNoTracking().ToListAsync(ct);
        var unknown = new Dictionary<(string, string), int>();
        void Unknown(string dim, string name) { var k = (dim, name.ToLowerInvariant()); unknown[k] = unknown.GetValueOrDefault(k) + 1; }
        var unknownNames = new Dictionary<(string, string), string>();

        foreach (var r in sheet.Rows)
        {
            void Issue(ImportSeverity s, string m) => plan.Issues.Add(new(s, r.SheetRow, null, $"{r.Code}: {m}"));
            if (dupCodes.Contains(r.Code)) continue;
            if (string.IsNullOrWhiteSpace(r.Title)) { Issue(ImportSeverity.Blocking, "Hendelse/risiko (tittel) mangler."); continue; }

            string? categoryName = null;
            if (r.Category is null) Issue(ImportSeverity.Warning, "Mangler Kategori (hver risiko skal ha nøyaktig én).");
            else
            {
                var parts = Regex.Split(r.Category, @"[,;|]+").Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                if (parts.Count > 1) Issue(ImportSeverity.Warning, $"Flere kategorier ({r.Category}); bare den første, «{parts[0]}», brukes. Registrer én risiko per kategori.");
                categoryName = parts[0];
                if (!values.Any(v => v.Dimension == ClassificationDimensions.Category && v.Name.Equals(categoryName, StringComparison.OrdinalIgnoreCase)))
                { Unknown(ClassificationDimensions.Category, categoryName); unknownNames[(ClassificationDimensions.Category, categoryName.ToLowerInvariant())] = categoryName; }
            }

            var areaNames = new List<string>();
            foreach (var written in r.Areas)
            {
                var name = AreaNameAliases.Resolve(ClassificationDimensions.Area, written);
                areaNames.Add(name);
                if (!values.Any(v => v.Dimension == ClassificationDimensions.Area && v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                { Unknown(ClassificationDimensions.Area, name); unknownNames[(ClassificationDimensions.Area, name.ToLowerInvariant())] = name; }
            }
            if (areaNames.Count == 0) Issue(ImportSeverity.Warning, "Mangler Område.");

            int? Scale(XlsxCell? c, string what)
            {
                if (c is null) return null;
                var n = c.Number ?? (double.TryParse(c.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (double?)null);
                if (n is { } v && v == Math.Floor(v) && v is >= 1 and <= 3) return (int)v;
                Issue(ImportSeverity.Warning, $"{what} «{c.Text}» er ikke 1–3; satt til ikke vurdert.");
                return null;
            }
            var probability = Scale(r.Probability, "Sannsynlighet");
            var consequence = Scale(r.Consequence, "Konsekvens");

            string status = RiskLists.Open;
            if (r.Status is null) Issue(ImportSeverity.Info, "Status mangler; satt til Åpen.");
            else if (RiskLists.Statuses.FirstOrDefault(s => s.Equals(r.Status, StringComparison.OrdinalIgnoreCase)) is { } known) status = known;
            else Issue(ImportSeverity.Warning, $"Status «{r.Status}» finnes ikke (Åpen, Pågår, Lukket); satt til Åpen.");

            if (r.DeadlineProblem is not null) Issue(ImportSeverity.Warning, $"Frist «{r.DeadlineProblem}» er ikke en dato; ignorert.");
            if (r.LastAssessedProblem is not null) Issue(ImportSeverity.Warning, $"Sist vurdert «{r.LastAssessedProblem}» er ikke en dato; ignorert.");
            if (r.Change is not null && r.Change.StartsWith("Slås sammen", StringComparison.OrdinalIgnoreCase))
                Issue(ImportSeverity.Warning, $"Gjennomgangen sier «{r.Change}». Raden importeres som den står; slå sammen i appen etterpå.");

            plan.Items.Add(new RiskItemPlan
            {
                SheetRow = r.SheetRow, Code = r.Code, Exists = existing.Contains(r.Code), Title = r.Title, CategoryName = categoryName, AreaNames = areaNames,
                Source = r, Probability = probability, Consequence = consequence, Status = status, Comment = r.Comment,
            });
        }

        plan.UnknownValues.AddRange(unknown.OrderBy(u => u.Key.Item1).ThenBy(u => u.Key.Item2).Select(u => new UnknownValue(u.Key.Item1, unknownNames[u.Key], u.Value)));

        var codes = plan.Items.Select(i => i.Code).Concat(existing).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var refs = await _db.PlanItems.AsNoTracking().Where(p => p.RiskRef != null).Select(p => p.RiskRef!).ToListAsync(ct);
        plan.PlanLinksToMake = refs.Sum(t => RiskLinker.CodesIn(t).Count(codes.Contains));
        if (plan.Items.Count == 0 && !plan.HasBlocking) plan.Issues.Add(new(ImportSeverity.Blocking, null, null, "Ingen rader kan importeres."));
        return plan;
    }

    /// <summary>Creates the Kategori/Område values the admin ticked ("dimension|name"), re-plans, and applies in one transaction.</summary>
    public async Task<RiskImportResult> ApplyAsync(RiskSheet sheet, IEnumerable<string> createValues, bool overwrite, CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var warnings = new List<string>();
        var valuesCreated = 0;
        foreach (var entry in createValues.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var cut = entry.IndexOf('|');
            if (cut <= 0) continue;
            var dimension = entry[..cut];
            if (!ClassificationDimensions.All.Contains(dimension)) continue;
            var r = await _lists.AddAsync(dimension, entry[(cut + 1)..], ct: ct);
            if (r.Ok) valuesCreated++; else warnings.Add(r.Error!);
        }

        _db.ChangeTracker.Clear();
        var plan = await PlanAsync(sheet, ct);
        if (plan.HasBlocking)
        {
            await tx.RollbackAsync(ct);
            return new(false, "Importen ble ikke gjennomført: " + string.Join(" ", plan.Issues.Where(i => i.Severity == ImportSeverity.Blocking).Select(i => i.Message)), 0, 0, 0, 0, 0, warnings);
        }

        var values = await _db.ClassificationValues.ToListAsync(ct);
        int? ValueId(string dim, string name) => values.FirstOrDefault(v => v.Dimension == dim && v.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id;

        var codes = plan.Items.Select(i => i.Code).ToList();
        var existing = (await _db.RiskItems.Include(r => r.Areas).Include(r => r.PlanItems).Where(r => codes.Contains(r.Code)).ToListAsync(ct))
            .ToDictionary(r => r.Code, StringComparer.OrdinalIgnoreCase);

        int created = 0, updated = 0, skipped = 0;
        foreach (var p in plan.Items)
        {
            RiskItem item;
            if (existing.TryGetValue(p.Code, out var found))
            {
                if (!overwrite) { skipped++; continue; }
                item = found; updated++;
                _db.RiskAreas.RemoveRange(item.Areas); item.Areas.Clear();
            }
            else { item = new RiskItem { Code = p.Code }; _db.RiskItems.Add(item); created++; }

            var s = p.Source;
            item.Title = p.Title; item.Facility = s.Facility; item.Barriers = s.Barriers; item.Documentation = s.Documentation;
            item.Probability = p.Probability; item.Consequence = p.Consequence; item.ActionsToConsider = s.Actions; item.Responsible = s.Responsible;
            item.Deadline = s.Deadline; item.Status = p.Status; item.Source = s.Source; item.LastAssessed = s.LastAssessed; item.Comment = p.Comment;

            item.CategoryId = p.CategoryName is null ? null : ValueId(ClassificationDimensions.Category, p.CategoryName);
            if (p.CategoryName is not null && item.CategoryId is null) warnings.Add($"{p.Code}: Kategori «{p.CategoryName}» finnes ikke i listen og er ikke satt.");
            foreach (var name in p.AreaNames)
            {
                if (ValueId(ClassificationDimensions.Area, name) is { } aid) { if (item.Areas.All(a => a.ClassificationValueId != aid)) item.Areas.Add(new RiskArea { ClassificationValueId = aid }); }
                else warnings.Add($"{p.Code}: Område «{name}» finnes ikke i listen og er ikke satt.");
            }
        }
        await _db.SaveChangesAsync(ct);
        var links = await RiskLinker.RelinkAsync(_db, ct);
        await tx.CommitAsync(ct);
        return new(true, null, created, updated, skipped, links, valuesCreated, warnings);
    }
}
