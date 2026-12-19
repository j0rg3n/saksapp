using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Models.ViewModels;
using SaksAppWeb.Services;

namespace SaksAppWeb.Controllers;

[Authorize]
public class PlanController : Controller
{
    private readonly ApplicationDbContext _db;

    public PlanController(ApplicationDbContext db)
    {
        _db = db;
    }

    /// <summary>Table of plan items. With <paramref name="id"/> the detail panel opens beside it.</summary>
    public async Task<IActionResult> Index(int? id, string? q, int? area = null, CancellationToken ct = default)
    {
        // Filtered in memory: SQLite's LIKE is case-insensitive for ASCII only (not æ, ø, å), and a
        // plan has a few hundred rows at most.
        var items = await _db.PlanItems.AsNoTracking().Include(x => x.Areas).ThenInclude(a => a.ClassificationValue)
            .OrderBy(x => x.Code).ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            bool Has(string? v) => v != null && v.Contains(q, StringComparison.OrdinalIgnoreCase);
            items = items.Where(x => Has(x.Code) || Has(x.Title) || Has(x.AreaText) || Has(x.Facility)).ToList();
        }

        var areaValues = await _db.ClassificationValues.AsNoTracking()
            .Where(v => v.Dimension == ClassificationDimensions.Area).OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync(ct);
        if (area is { } a && areaValues.Any(v => v.Id == a))
        {
            var related = ClassificationTree.RelatedIds(areaValues, a);
            items = items.Where(x => x.Areas.Any(ar => related.Contains(ar.ClassificationValueId))).ToList();
            ViewBag.AreaFilter = a;
        }
        ViewBag.AreaOptions = ClassificationTree.Flatten(areaValues).Select(x => new SaksAppWeb.Models.ViewModels.AreaFilterOption(x.Value.Id, x.Value.Name, x.Depth)).ToList();

        ViewBag.Query = q;
        ViewBag.SelectedId = id;
        ViewBag.Selected = id is null ? null : await LoadDetailed(id.Value, ct);
        ViewBag.PriceYear = (await _db.PlanSettings.AsNoTracking().FirstOrDefaultAsync(ct))?.PriceYear;
        return View(items);
    }

    /// <summary>Detail panel content (loaded into the side panel).</summary>
    public async Task<IActionResult> Details(int id, CancellationToken ct = default)
    {
        var item = await LoadDetailed(id, ct);
        if (item is null) return NotFound();
        return PartialView("_Details", item);
    }

    private Task<PlanItem?> LoadDetailed(int id, CancellationToken ct) =>
        _db.PlanItems.AsNoTracking()
            .Include(x => x.Areas).ThenInclude(a => a.ClassificationValue)
            .Include(x => x.Events).ThenInclude(e => e.CaseEvent)
            .Include(x => x.Risks).ThenInclude(r => r.RiskItem)
            .Include(x => x.DependsOn).ThenInclude(d => d.DependsOnPlanItem)
            .Include(x => x.RequiredBy).ThenInclude(d => d.PlanItem)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

    public async Task<IActionResult> Edit(int id, CancellationToken ct = default)
    {
        var p = await _db.PlanItems.AsNoTracking().Include(x => x.Areas).Include(x => x.DependsOn).ThenInclude(d => d.DependsOnPlanItem)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return NotFound();
        var vm = new PlanFormVm
        {
            Id = p.Id, Code = p.Code, Title = p.Title, AreaIds = p.Areas.Select(a => a.ClassificationValueId).ToList(), Facility = p.Facility,
            MeasureType = p.MeasureType, PerformedBy = p.PerformedBy, Trigger = p.Trigger, Priority = p.Priority, SuggestedSupplier = p.SuggestedSupplier,
            LastPerformedYear = p.LastPerformedYear, IntervalCount = p.IntervalCount, IntervalUnit = p.IntervalUnit, NextYear = p.NextYear,
            CostPerTime = p.CostPerTime, CostBasis = p.CostBasis, RiskRef = p.RiskRef, Comment = p.Comment,
            DependsOn = string.Join(", ", p.DependsOn.Select(d => d.DependsOnPlanItem.Code).OrderBy(c => c)),
        };
        await LoadOptions(vm, ct);
        return View("Form", vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, PlanFormVm vm, CancellationToken ct = default)
    {
        var item = await _db.PlanItems.Include(x => x.Areas).Include(x => x.DependsOn).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (item is null) return NotFound();
        vm.Id = id; vm.Code = item.Code;
        var dependencies = await ValidateAsync(vm, item, ct);
        if (!ModelState.IsValid) { await LoadOptions(vm, ct); return View("Form", vm); }

        Apply(item, vm, dependencies);
        if (item.NextYear is null)
        {
            var priceYear = (await _db.PlanSettings.AsNoTracking().FirstOrDefaultAsync(ct))?.PriceYear ?? DateTime.UtcNow.Year;
            item.NextYear = PlanCostService.ComputeNextYear(item, priceYear + 1);
        }
        await _db.SaveChangesAsync(ct);
        await RiskLinker.RelinkAsync(_db, ct);
        return RedirectToAction(nameof(Index), new { id });
    }

    private static void Apply(PlanItem item, PlanFormVm vm, List<int> dependencies)
    {
        string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        item.Title = vm.Title.Trim(); item.Facility = Clean(vm.Facility); item.MeasureType = Clean(vm.MeasureType); item.PerformedBy = Clean(vm.PerformedBy);
        item.Trigger = Clean(vm.Trigger); item.Priority = vm.Priority; item.SuggestedSupplier = Clean(vm.SuggestedSupplier);
        item.LastPerformedYear = vm.LastPerformedYear; item.NextYear = vm.NextYear; item.CostPerTime = vm.CostPerTime; item.CostBasis = Clean(vm.CostBasis);
        item.RiskRef = Clean(vm.RiskRef); item.Comment = Clean(vm.Comment);
        item.IntervalCount = vm.IntervalCount; item.IntervalUnit = vm.IntervalCount is null ? null : vm.IntervalUnit;

        var want = vm.AreaIds.Distinct().ToHashSet();
        foreach (var gone in item.Areas.Where(a => !want.Contains(a.ClassificationValueId)).ToList()) item.Areas.Remove(gone);
        foreach (var areaId in want.Where(a => item.Areas.All(x => x.ClassificationValueId != a))) item.Areas.Add(new PlanItemArea { ClassificationValueId = areaId });

        var deps = dependencies.ToHashSet();
        foreach (var gone in item.DependsOn.Where(d => !deps.Contains(d.DependsOnPlanItemId)).ToList()) item.DependsOn.Remove(gone);
        foreach (var dep in deps.Where(d => item.DependsOn.All(x => x.DependsOnPlanItemId != d))) item.DependsOn.Add(new PlanItemDependency { DependsOnPlanItemId = dep });
    }

    /// <summary>Checks the choices; returns the ids of the plan items named in "Må utføres etter".</summary>
    private async Task<List<int>> ValidateAsync(PlanFormVm vm, PlanItem current, CancellationToken ct)
    {
        // A value already on the item stays valid even if it is not in the fixed list (an unmatched import value).
        if (!string.IsNullOrWhiteSpace(vm.Trigger) && !PlanLists.Triggers.Contains(vm.Trigger) && vm.Trigger != current.Trigger)
            ModelState.AddModelError(nameof(vm.Trigger), "Velg en trigger fra listen.");
        if (!string.IsNullOrWhiteSpace(vm.PerformedBy) && !PlanLists.PerformedBy.Contains(vm.PerformedBy) && vm.PerformedBy != current.PerformedBy)
            ModelState.AddModelError(nameof(vm.PerformedBy), "Velg fra listen.");
        if (vm.IntervalCount is not null && !PlanLists.IntervalUnits.Contains(vm.IntervalUnit ?? ""))
            ModelState.AddModelError(nameof(vm.IntervalUnit), "Velg enhet for intervallet.");

        if (!string.IsNullOrWhiteSpace(vm.Facility) && vm.Facility != current.Facility
            && !await _db.ClassificationValues.AnyAsync(v => v.Dimension == ClassificationDimensions.Facility && v.IsActive && v.Name == vm.Facility, ct))
            ModelState.AddModelError(nameof(vm.Facility), "Velg et anlegg fra listen (en administrator legger til nye under «Lister»).");

        var areaIds = vm.AreaIds.Distinct().ToList();
        if (areaIds.Count > 0 && await _db.ClassificationValues.CountAsync(v => areaIds.Contains(v.Id) && v.Dimension == ClassificationDimensions.Area, ct) != areaIds.Count)
            ModelState.AddModelError(nameof(vm.AreaIds), "Ukjent område.");

        var codes = (vm.DependsOn ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToUpperInvariant()).Distinct().ToList();
        var found = await _db.PlanItems.AsNoTracking().Where(p => codes.Contains(p.Code)).Select(p => new { p.Id, p.Code }).ToListAsync(ct);
        var missing = codes.Where(c => found.All(f => f.Code != c)).ToList();
        if (missing.Count > 0) ModelState.AddModelError(nameof(vm.DependsOn), "Ukjent plan-ID: " + string.Join(", ", missing));
        if (codes.Contains(current.Code.ToUpperInvariant())) ModelState.AddModelError(nameof(vm.DependsOn), "Et tiltak kan ikke vente på seg selv.");
        return found.Select(f => f.Id).ToList();
    }

    private async Task LoadOptions(PlanFormVm vm, CancellationToken ct)
    {
        var areas = await _db.ClassificationValues.AsNoTracking().Where(v => v.Dimension == ClassificationDimensions.Area && (v.IsActive || vm.AreaIds.Contains(v.Id)))
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync(ct);
        var folders = areas.Where(v => v.ParentId != null).Select(v => v.ParentId!.Value).ToHashSet();
        vm.Areas = ClassificationTree.Flatten(areas).Select(x => new ClassificationOption(x.Value.Id, x.Value.Name, x.Value.IsActive, x.Depth, folders.Contains(x.Value.Id))).ToList();
        vm.Facilities = await _db.ClassificationValues.AsNoTracking().Where(v => v.Dimension == ClassificationDimensions.Facility && v.IsActive)
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Name).Select(v => v.Name).ToListAsync(ct);
        vm.MeasureTypes = await _db.PlanItems.AsNoTracking().Where(p => p.MeasureType != null).Select(p => p.MeasureType!).Distinct().OrderBy(t => t).ToListAsync(ct);
    }

    /// <summary>Year-by-year cost as stacked bars, one segment per plan item.</summary>
    public async Task<IActionResult> Cost(int? from, int? to, CancellationToken ct = default)
    {
        var items = await _db.PlanItems.AsNoTracking().Include(x => x.Areas).ThenInclude(a => a.ClassificationValue).ToListAsync(ct);
        var settings = await _db.PlanSettings.AsNoTracking().FirstOrDefaultAsync(ct);

        var start = Math.Clamp(from ?? DateTime.UtcNow.Year + 1, 2000, 2200);
        var end = Math.Clamp(to ?? start + 29, start, Math.Min(start + 60, 2260));

        // The chart colours by the top-level group of an item's first Område (Fellesarealer, Bygningen utvendig, …)
        var areaValues = await _db.ClassificationValues.AsNoTracking().Where(v => v.Dimension == ClassificationDimensions.Area).ToListAsync(ct);
        ViewBag.AreaGroup = (Func<PlanItem, string>)(i => PlanAreaGroups.GroupOf(areaValues, i));

        ViewBag.PriceYear = settings?.PriceYear;
        ViewBag.Skipped = items.Count(i => !PlanCostService.InChart(i));
        return View(PlanCostService.Yearly(items, start, end));
    }
}
