using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;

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
    public async Task<IActionResult> Index(int? id, string? q, CancellationToken ct = default)
    {
        var query = _db.PlanItems.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            query = query.Where(x => x.Code.Contains(q) || x.Title.Contains(q) ||
                                     (x.Area != null && x.Area.Contains(q)) ||
                                     (x.Facility != null && x.Facility.Contains(q)));
        }

        var items = await query.OrderBy(x => x.Code).ToListAsync(ct);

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
            .Include(x => x.DependsOn).ThenInclude(d => d.DependsOnPlanItem)
            .Include(x => x.RequiredBy).ThenInclude(d => d.PlanItem)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
}
