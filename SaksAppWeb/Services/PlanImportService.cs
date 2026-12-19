using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

/// <summary>One data row of the plan workbook, read but not checked against the database.</summary>
public sealed class PlanRow
{
    public int SheetRow { get; init; }
    public string Code { get; init; } = "";
    public List<string> Areas { get; init; } = new();
    public string? Facility { get; init; }
    public string Title { get; init; } = "";
    public string? MeasureType { get; init; }
    public string? PerformedBy { get; init; }
    public string? Trigger { get; init; }
    public List<string> DependsOn { get; init; } = new();
    public string? CoveredBy { get; init; }
    public string? Comment { get; init; }
    public string? Supplier { get; init; }
    public XlsxCell? LastYear { get; init; }
    public XlsxCell? Interval { get; init; }
    public XlsxCell? NextYear { get; init; }
    public XlsxCell? Cost { get; init; }
    public string? CostBasis { get; init; }
    public XlsxCell? Priority { get; init; }
    public string? RiskRef { get; init; }
    public List<int> EventIds { get; init; } = new();
    public string? EventIdsProblem { get; init; }
}

public sealed class PlanSheet
{
    public List<PlanRow> Rows { get; } = new();
    public List<string> Problems { get; } = new();

    /// <summary>The year named in the cost column's header, such as "Kostnad per gang (tusen kr, 2026)".</summary>
    public int? PriceYear { get; set; }
}

/// <summary>Reads the Vedlikeholdsplan sheet by header text.</summary>
public static class PlanSheetParser
{
    public const string DefaultSheetName = "Vedlikeholdsplan";

    public static PlanSheet Parse(XlsxSheet sheet)
    {
        var result = new PlanSheet();
        var header = sheet.Rows.FirstOrDefault();
        if (header is null) { result.Problems.Add("Arket er tomt."); return result; }

        int? Find(Func<string, bool> match) =>
            header.Cells.Where(c => match(Regex.Replace(c.Value.Text.Trim(), @"\s+", " "))).Select(c => (int?)c.Key).FirstOrDefault();
        bool Eq(string h, string v) => h.Equals(v, StringComparison.OrdinalIgnoreCase);
        bool Sw(string h, string v) => h.StartsWith(v, StringComparison.OrdinalIgnoreCase);

        var id = Find(h => Eq(h, "ID")); var area = Find(h => Eq(h, "Område")); var facility = Find(h => Eq(h, "Anlegg"));
        var title = Find(h => Eq(h, "Tiltak")); var type = Find(h => Eq(h, "Tiltakstype")); var by = Find(h => Eq(h, "Utføres av"));
        var trigger = Find(h => Eq(h, "Trigger")); var dependsOn = Find(h => Eq(h, "Må utføres etter"));
        var covered = Find(h => Sw(h, "Mulig allerede dekket")); var comment = Find(h => Eq(h, "Kommentar"));
        var supplier = Find(h => Sw(h, "Foreslått leverandør")); var last = Find(h => Sw(h, "Sist utført"));
        var interval = Find(h => Sw(h, "Intervall")); var next = Find(h => Eq(h, "Neste år"));
        var cost = Find(h => Sw(h, "Kostnad per gang")); var basis = Find(h => Eq(h, "Kostnadsgrunnlag"));
        var priority = Find(h => Sw(h, "Prioritet")); var risk = Find(h => Sw(h, "Risiko")); var avvik = Find(h => Sw(h, "Avvik-ref"));

        void Require(int? c, string name) { if (c is null) result.Problems.Add($"Fant ikke kolonnen «{name}» i arket."); }
        Require(id, "ID"); Require(area, "Område"); Require(facility, "Anlegg"); Require(title, "Tiltak"); Require(type, "Tiltakstype");
        Require(by, "Utføres av"); Require(trigger, "Trigger"); Require(last, "Sist utført (år)"); Require(interval, "Intervall (år)");
        Require(next, "Neste år"); Require(cost, "Kostnad per gang"); Require(priority, "Prioritet");
        if (result.Problems.Count > 0) return result;

        var headerYear = Regex.Match(header.Cells[cost!.Value].Text, @"\b(20\d{2})\b");
        if (headerYear.Success) result.PriceYear = int.Parse(headerYear.Value, CultureInfo.InvariantCulture);

        foreach (var row in sheet.Rows.Skip(1))
        {
            XlsxCell? Cell(int? c) => c is { } i && row.Cells.TryGetValue(i, out var cell) ? cell : null;
            string? Text(int? c) => Cell(c)?.Text.Trim() is { Length: > 0 } t ? t : null;

            var code = Text(id);
            if (code is null || !Regex.IsMatch(code, @"^V-\d+$", RegexOptions.IgnoreCase))
            {
                // A mistyped or missing ID on a row that looks like a plan row is a problem; sum rows and notes under the
                // table carry only text in the title column and are ignored
                if (Text(title) is not null && (Text(area) ?? Text(facility) ?? Text(type) ?? Text(by) ?? Text(trigger)) is not null) result.Problems.Add($"Rad {row.RowNumber}: «{code ?? "(tom)"}» er ikke en gyldig plan-ID (forventet V-nnn).");
                continue;
            }

            var (eventIds, eventProblem) = ParseIds(Text(avvik));
            result.Rows.Add(new PlanRow
            {
                SheetRow = row.RowNumber, Code = code.ToUpperInvariant(),
                Areas = (Text(area) is { } a ? Regex.Split(a, @"[,;|]+") : []).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Facility = Text(facility), Title = Text(title) ?? "", MeasureType = Text(type), PerformedBy = Text(by), Trigger = Text(trigger),
                DependsOn = (Text(dependsOn) is { } d ? Regex.Split(d, @"[,;|\s]+") : []).Where(x => x.Length > 0).Select(x => x.ToUpperInvariant()).Distinct().ToList(),
                CoveredBy = Text(covered), Comment = Text(comment), Supplier = Text(supplier),
                LastYear = Cell(last), Interval = Cell(interval), NextYear = Cell(next), Cost = Cell(cost), CostBasis = Text(basis),
                Priority = Cell(priority), RiskRef = Text(risk), EventIds = eventIds, EventIdsProblem = eventProblem,
            });
        }
        return result;
    }

    private static (List<int>, string?) ParseIds(string? text)
    {
        var ids = new List<int>(); var bad = new List<string>();
        foreach (var t in Regex.Split(text ?? "", @"[,;|\s]+").Where(x => x.Length > 0))
        {
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n > 0 && n == Math.Floor(n) && n < int.MaxValue)
            { if (!ids.Contains((int)n)) ids.Add((int)n); }
            else bad.Add(t);
        }
        return (ids, bad.Count == 0 ? null : $"Kan ikke tolke «{string.Join("», «", bad)}» som hendelses-Id i Avvik-ref.");
    }
}

/// <summary>A plan row that passed the checks, with the values to store.</summary>
public sealed class PlanItemPlan
{
    public int SheetRow { get; init; }
    public string Code { get; init; } = "";
    public bool Exists { get; init; }
    public string Title { get; init; } = "";
    public string? Facility { get; init; }
    public string? MeasureType { get; init; }
    public string? PerformedBy { get; init; }
    public string? Trigger { get; init; }
    public string? Comment { get; init; }
    public string? Supplier { get; init; }
    public int? LastYear { get; init; }
    public int? IntervalCount { get; init; }
    public string? IntervalUnit { get; init; }
    public int? NextYear { get; init; }
    public decimal? Cost { get; init; }
    public string? CostBasis { get; init; }
    public int? Priority { get; init; }
    public string? RiskRef { get; init; }
    public List<string> AreaNames { get; init; } = new();   // as written, aliases resolved at apply time
    public List<string> DependsOn { get; init; } = new();
    public List<int> EventIds { get; init; } = new();
}

public sealed class PlanImportPlan
{
    public int SheetRows { get; set; }
    public List<PlanItemPlan> Items { get; } = new();
    public List<ImportIssue> Issues { get; } = new();
    public List<UnknownValue> UnknownAreas { get; } = new();
    public int? PriceYear { get; set; }
    public bool PriceYearChanges { get; set; }
    public int Skipped { get; set; }   // Utgår
    public int HeldBack { get; set; }  // Duplikat?
    public int New => Items.Count(i => !i.Exists);
    public int Existing => Items.Count(i => i.Exists);
    public int Dependencies => Items.Sum(i => i.DependsOn.Count);
    public int EventLinks => Items.Sum(i => i.EventIds.Count);
    public int NextYearComputed { get; set; }
    public bool HasBlocking => Issues.Any(i => i.Severity == ImportSeverity.Blocking);
}

public sealed record PlanImportResult(bool Ok, string? Error, int Created, int Updated, int SkippedExisting, int Dependencies, int EventLinks,
    int AreasCreated, List<string> Warnings);

/// <summary>
/// First import of the plan workbook (SPEC: Vedlikeholdsplan). Dry run first; apply re-plans and runs in one transaction.
/// Existing plan IDs are left alone unless the admin asks to overwrite them.
/// </summary>
public class PlanImportService
{
    private readonly ApplicationDbContext _db;
    private readonly ClassificationListService _lists;

    public PlanImportService(ApplicationDbContext db, ClassificationListService lists)
    {
        _db = db;
        _lists = lists;
    }

    public async Task<PlanImportPlan> PlanAsync(PlanSheet sheet, CancellationToken ct = default)
    {
        var plan = new PlanImportPlan { SheetRows = sheet.Rows.Count, PriceYear = sheet.PriceYear };
        foreach (var p in sheet.Problems) plan.Issues.Add(new(ImportSeverity.Blocking, null, null, p));
        if (sheet.Problems.Count > 0) return plan;

        var settings = await _db.PlanSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var anyItems = await _db.PlanItems.AnyAsync(ct);
        if (sheet.PriceYear is null)
            plan.Issues.Add(new(ImportSeverity.Warning, null, null, "Kostnadskolonnens overskrift har ikke noe prisår; prisåret i appen er uendret."));
        else if (settings is not null && anyItems && settings.PriceYear != sheet.PriceYear)
            plan.Issues.Add(new(ImportSeverity.Blocking, null, null, $"Arket oppgir kostnader i {sheet.PriceYear}-kroner, men planen i appen står i {settings.PriceYear}-kroner. Kostnadene kan ikke blandes."));
        plan.PriceYearChanges = sheet.PriceYear is not null && settings?.PriceYear != sheet.PriceYear;
        var priceYear = sheet.PriceYear ?? settings?.PriceYear ?? DateTime.UtcNow.Year;

        foreach (var g in sheet.Rows.GroupBy(r => r.Code).Where(g => g.Count() > 1))
            plan.Issues.Add(new(ImportSeverity.Blocking, null, null, $"{g.Key} står på flere rader ({string.Join(", ", g.Select(r => r.SheetRow))})."));
        var dup = sheet.Rows.GroupBy(r => r.Code).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();

        var existing = (await _db.PlanItems.AsNoTracking().Select(p => p.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var areas = await _db.ClassificationValues.AsNoTracking().Where(v => v.Dimension == ClassificationDimensions.Area).ToListAsync(ct);
        var wantedEvents = sheet.Rows.SelectMany(r => r.EventIds).Distinct().ToList();
        var knownEvents = (await _db.CaseEvents.AsNoTracking().Where(e => wantedEvents.Contains(e.Id) && (e.Category == CaseEventCategories.Avvik || e.Category == CaseEventCategories.Tiltak))
            .Select(e => e.Id).ToListAsync(ct)).ToHashSet();

        var unknown = new Dictionary<string, (string Name, int Rows)>(StringComparer.OrdinalIgnoreCase);
        var skippedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var willExist = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        foreach (var r in sheet.Rows.Where(r => !dup.Contains(r.Code) && !IsExcluded(r.Trigger))) willExist.Add(r.Code);

        foreach (var r in sheet.Rows)
        {
            void Issue(ImportSeverity s, string m) => plan.Issues.Add(new(s, r.SheetRow, null, $"{r.Code}: {m}"));
            if (dup.Contains(r.Code)) continue;

            var trig = r.Trigger?.Trim();
            if (trig is not null && trig.Equals("Utgår", StringComparison.OrdinalIgnoreCase)) { plan.Skipped++; skippedCodes.Add(r.Code); Issue(ImportSeverity.Info, "Utgår, importeres ikke."); continue; }
            if (trig is not null && trig.StartsWith("Duplikat", StringComparison.OrdinalIgnoreCase)) { plan.HeldBack++; skippedCodes.Add(r.Code); Issue(ImportSeverity.Warning, "Mulig duplikat, holdt tilbake til gjennomgang."); continue; }
            if (string.IsNullOrWhiteSpace(r.Title)) { Issue(ImportSeverity.Blocking, "Tiltak (tittel) mangler."); continue; }

            var comment = r.Comment;
            string? trigger = null;
            if (trig is not null)
            {
                trigger = PlanLists.Triggers.FirstOrDefault(t => t.Equals(trig, StringComparison.OrdinalIgnoreCase));
                if (trigger is null)
                {
                    Issue(ImportSeverity.Warning, $"Trigger «{trig}» finnes ikke i listen; satt til ikke avklart, og teksten er lagt først i kommentaren.");
                    comment = $"Opprinnelig trigger: «{trig}». {comment}".Trim();
                }
            }

            string? performedBy = null;
            if (r.PerformedBy is not null)
            {
                var normalised = Regex.Replace(r.PerformedBy, @"[()]", "").Trim();
                performedBy = PlanLists.PerformedBy.FirstOrDefault(p => p.Equals(normalised, StringComparison.OrdinalIgnoreCase));
                if (performedBy is null) Issue(ImportSeverity.Warning, $"Utføres av «{r.PerformedBy}» finnes ikke i listen; satt til tom.");
            }

            var areaNames = new List<string>();
            foreach (var written in r.Areas)
            {
                var name = AreaNameAliases.Resolve(ClassificationDimensions.Area, written);
                areaNames.Add(name);
                if (areas.All(a => !string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
                    unknown[name] = unknown.TryGetValue(name, out var u) ? (u.Name, u.Rows + 1) : (name, 1);
            }
            if (areaNames.Count == 0) Issue(ImportSeverity.Warning, "Mangler Område.");

            int? Year(XlsxCell? c, string what)
            {
                if (c is null) return null;
                var n = c.Number ?? (double.TryParse(c.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (double?)null);
                if (n is { } v && v == Math.Floor(v) && v is >= 1800 and <= 2300) return (int)v;
                var uncertain = Regex.Match(c.Text.Trim(), @"^(\d{4})\s*\?$");
                if (uncertain.Success)
                {
                    Issue(ImportSeverity.Info, $"{what} «{c.Text.Trim()}» er lest som {uncertain.Groups[1].Value} (usikkert år i arket).");
                    return int.Parse(uncertain.Groups[1].Value, CultureInfo.InvariantCulture);
                }
                if (!Regex.IsMatch(c.Text.Trim(), @"^(tbd|ukjent|usikker|-|–|—)", RegexOptions.IgnoreCase)) Issue(ImportSeverity.Warning, $"{what} «{c.Text}» er ikke et årstall; ignorert.");
                return null;
            }

            var (count, unit) = ReadInterval(r.Interval, msg => Issue(ImportSeverity.Warning, msg));
            var last = Year(r.LastYear, "Sist utført");
            var next = Year(r.NextYear, "Neste år");
            var probe = new PlanItem { LastPerformedYear = last, IntervalCount = count, IntervalUnit = unit };
            if (next is null && PlanCostService.ComputeNextYear(probe, priceYear + 1) is { } computed)
            {
                next = computed; plan.NextYearComputed++;
                Issue(ImportSeverity.Info, $"Neste år manglet; regnet ut som {computed} (sist utført + intervall).");
            }

            decimal? cost = null;
            if (r.Cost is not null)
            {
                var n = r.Cost.Number ?? (decimal.TryParse(r.Cost.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (double?)(double)d : null);
                if (n is { } v && v >= 0) cost = (decimal)v;
                else if (!Regex.IsMatch(r.Cost.Text.Trim(), @"^(tbd|ukjent|-|–|—)", RegexOptions.IgnoreCase)) Issue(ImportSeverity.Warning, $"Kostnad «{r.Cost.Text}» er ikke et tall; ignorert.");
            }

            int? priority = null;
            if (r.Priority is not null)
            {
                if (r.Priority.Number is { } p && p == Math.Floor(p) && p is >= 1 and <= 4) priority = (int)p;
                else Issue(ImportSeverity.Warning, $"Prioritet «{r.Priority.Text}» er ikke 1–4; ignorert.");
            }

            if (r.CoveredBy is not null) Issue(ImportSeverity.Info, $"«Mulig allerede dekket av» ({r.CoveredBy}) brukes ikke ved import.");
            if (r.EventIdsProblem is not null) Issue(ImportSeverity.Warning, r.EventIdsProblem);
            var events = new List<int>();
            foreach (var e in r.EventIds)
            {
                if (knownEvents.Contains(e)) events.Add(e);
                else Issue(ImportSeverity.Warning, $"Avvik-ref {e}: finnes ikke som avvik eller tiltak i appen; koblingen er hoppet over.");
            }

            var deps = new List<string>();
            foreach (var d in r.DependsOn)
            {
                if (d.Equals(r.Code, StringComparison.OrdinalIgnoreCase)) Issue(ImportSeverity.Warning, "Avhenger av seg selv; hoppet over.");
                else if (skippedCodes.Contains(d) || !willExist.Contains(d)) Issue(ImportSeverity.Warning, $"Må utføres etter {d}: finnes ikke i planen (utgår, holdt tilbake eller mangler); hoppet over.");
                else deps.Add(d);
            }

            plan.Items.Add(new PlanItemPlan
            {
                SheetRow = r.SheetRow, Code = r.Code, Exists = existing.Contains(r.Code), Title = r.Title, Facility = r.Facility, MeasureType = r.MeasureType,
                PerformedBy = performedBy, Trigger = trigger, Comment = comment, Supplier = r.Supplier, LastYear = last,
                IntervalCount = count, IntervalUnit = unit, NextYear = next, Cost = cost, CostBasis = r.CostBasis, Priority = priority,
                RiskRef = r.RiskRef, AreaNames = areaNames, DependsOn = deps, EventIds = events,
            });
        }

        plan.UnknownAreas.AddRange(unknown.Values.OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).Select(u => new UnknownValue(ClassificationDimensions.Area, u.Name, u.Rows)));
        if (plan.Items.Count == 0 && !plan.HasBlocking) plan.Issues.Add(new(ImportSeverity.Blocking, null, null, "Ingen rader kan importeres."));
        return plan;
    }

    private static bool IsExcluded(string? trigger) =>
        trigger is not null && (trigger.Trim().Equals("Utgår", StringComparison.OrdinalIgnoreCase) || trigger.Trim().StartsWith("Duplikat", StringComparison.OrdinalIgnoreCase));

    /// <summary>The sheet states intervals in years: whole years stay years, 0.25 becomes 3 months, other fractions months or weeks.</summary>
    public static (int? count, string? unit) ReadInterval(XlsxCell? cell, Action<string> warn)
    {
        if (cell is null) return (null, null);
        var n = cell.Number ?? (double.TryParse(cell.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (double?)null);
        if (n is not { } v || v <= 0)
        {
            if (!Regex.IsMatch(cell.Text.Trim(), @"^(tbd|ukjent|engang|-|–|—|0)$", RegexOptions.IgnoreCase)) warn($"Intervall «{cell.Text}» er ikke et tall; ignorert.");
            return (null, null);
        }
        if (v >= 1 && Math.Abs(v - Math.Round(v)) < 0.001) return ((int)Math.Round(v), PlanLists.UnitYears);
        var months = v * 12;
        if (Math.Abs(months - Math.Round(months)) < 0.05) return ((int)Math.Round(months), PlanLists.UnitMonths);
        return ((int)Math.Max(1, Math.Round(v * 52)), PlanLists.UnitWeeks);
    }

    /// <summary>Creates the Område values the admin chose, re-plans against current data, and applies everything in one transaction.</summary>
    public async Task<PlanImportResult> ApplyAsync(PlanSheet sheet, IEnumerable<string> createAreas, bool overwrite, CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var warnings = new List<string>();
        var areasCreated = 0;
        foreach (var name in createAreas.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var r = await _lists.AddAsync(ClassificationDimensions.Area, name, ct: ct);
            if (r.Ok) areasCreated++; else warnings.Add(r.Error!);
        }

        _db.ChangeTracker.Clear();
        var plan = await PlanAsync(sheet, ct);
        if (plan.HasBlocking)
        {
            await tx.RollbackAsync(ct);
            return new(false, "Importen ble ikke gjennomført: " + string.Join(" ", plan.Issues.Where(i => i.Severity == ImportSeverity.Blocking).Select(i => i.Message)), 0, 0, 0, 0, 0, 0, warnings);
        }

        var settings = await _db.PlanSettings.FirstOrDefaultAsync(ct);
        if (plan.PriceYear is { } py)
        {
            if (settings is null) _db.PlanSettings.Add(new PlanSettings { PriceYear = py });
            else settings.PriceYear = py;
        }

        var areaValues = await _db.ClassificationValues.Where(v => v.Dimension == ClassificationDimensions.Area).ToListAsync(ct);
        int? AreaId(string name) => areaValues.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))?.Id;

        var codes = plan.Items.Select(i => i.Code).ToList();
        var existing = (await _db.PlanItems.Include(p => p.Areas).Include(p => p.Events).Include(p => p.Risks).Include(p => p.DependsOn)
            .Where(p => codes.Contains(p.Code)).ToListAsync(ct)).ToDictionary(p => p.Code, StringComparer.OrdinalIgnoreCase);

        int created = 0, updated = 0, skippedExisting = 0;
        var byCode = new Dictionary<string, PlanItem>(StringComparer.OrdinalIgnoreCase);
        var touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in plan.Items)
        {
            PlanItem item;
            if (existing.TryGetValue(p.Code, out var found))
            {
                byCode[p.Code] = found;
                if (!overwrite) { skippedExisting++; continue; }
                item = found; updated++;
                _db.PlanItemAreas.RemoveRange(item.Areas); _db.PlanItemEvents.RemoveRange(item.Events); _db.PlanItemDependencies.RemoveRange(item.DependsOn);
                item.Areas.Clear(); item.Events.Clear(); item.DependsOn.Clear();   // risk links stay: RiskLinker only adds the missing ones
            }
            else
            {
                item = new PlanItem { Code = p.Code };
                _db.PlanItems.Add(item); created++;
                byCode[p.Code] = item;
            }
            touched.Add(p.Code);

            item.Title = p.Title; item.Facility = p.Facility; item.MeasureType = p.MeasureType; item.PerformedBy = p.PerformedBy; item.Trigger = p.Trigger;
            item.Comment = p.Comment; item.SuggestedSupplier = p.Supplier; item.LastPerformedYear = p.LastYear; item.IntervalCount = p.IntervalCount;
            item.IntervalUnit = p.IntervalUnit; item.NextYear = p.NextYear; item.CostPerTime = p.Cost; item.CostBasis = p.CostBasis; item.Priority = p.Priority;
            item.RiskRef = p.RiskRef;

            foreach (var name in p.AreaNames)
            {
                if (AreaId(name) is { } aid && item.Areas.All(a => a.ClassificationValueId != aid)) item.Areas.Add(new PlanItemArea { ClassificationValueId = aid });
                else if (AreaId(name) is null) warnings.Add($"{p.Code}: Område «{name}» finnes ikke i listen og er ikke satt.");
            }
            foreach (var e in p.EventIds) item.Events.Add(new PlanItemEvent { CaseEventId = e });
        }
        await _db.SaveChangesAsync(ct);

        int deps = 0;
        foreach (var p in plan.Items.Where(i => touched.Contains(i.Code)))
            foreach (var d in p.DependsOn)
                if (byCode.TryGetValue(d, out var target) || (target = await _db.PlanItems.FirstOrDefaultAsync(x => x.Code == d, ct)) != null)
                {
                    _db.PlanItemDependencies.Add(new PlanItemDependency { PlanItemId = byCode[p.Code].Id, DependsOnPlanItemId = target.Id });
                    deps++;
                }
        await _db.SaveChangesAsync(ct);
        await RiskLinker.RelinkAsync(_db, ct);

        await tx.CommitAsync(ct);
        return new(true, null, created, updated, skippedExisting, deps, plan.Items.Where(i => touched.Contains(i.Code)).Sum(i => i.EventIds.Count), areasCreated, warnings);
    }
}
