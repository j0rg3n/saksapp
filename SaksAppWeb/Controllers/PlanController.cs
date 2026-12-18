using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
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
