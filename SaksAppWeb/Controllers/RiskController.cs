using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Filters;
using SaksAppWeb.Models;
using SaksAppWeb.Models.ViewModels;
using SaksAppWeb.Services;

namespace SaksAppWeb.Controllers;

[Authorize]
public class RiskController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;

    public RiskController(ApplicationDbContext db, UserManager<ApplicationUser> users)
    {
        _db = db;
        _users = users;
    }

    /// <summary>Table of risks, highest score first. With <paramref name="id"/> the detail panel opens beside it.</summary>
    public async Task<IActionResult> Index(int? id, string? q, int? category = null, int? area = null, string? status = null, CancellationToken ct = default)
    {
        // Filtered in memory: SQLite's LIKE is case-insensitive for ASCII only (not æ, ø, å); a register has a few hundred rows at most.
        var items = await _db.RiskItems.AsNoTracking().Include(r => r.Category).Include(r => r.Areas).ThenInclude(a => a.ClassificationValue).ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            bool Has(string? v) => v != null && v.Contains(q, StringComparison.OrdinalIgnoreCase);
            items = items.Where(x => Has(x.Code) || Has(x.Title) || Has(x.AreaText) || Has(x.Facility) || Has(x.Barriers) || Has(x.ActionsToConsider)).ToList();
        }
        if (category is { } c) items = items.Where(x => x.CategoryId == c).ToList();
        if (!string.IsNullOrEmpty(status) && RiskLists.Statuses.Contains(status)) items = items.Where(x => x.Status == status).ToList();

        var values = await _db.ClassificationValues.AsNoTracking().OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync(ct);
        var areaValues = values.Where(v => v.Dimension == ClassificationDimensions.Area).ToList();
        if (area is { } a && areaValues.Any(v => v.Id == a))
        {
            var related = ClassificationTree.RelatedIds(areaValues, a);
            items = items.Where(x => x.Areas.Any(ar => related.Contains(ar.ClassificationValueId))).ToList();
        }

        ViewBag.Categories = values.Where(v => v.Dimension == ClassificationDimensions.Category).ToList();
        ViewBag.AreaOptions = ClassificationTree.Flatten(areaValues).Select(x => new AreaFilterOption(x.Value.Id, x.Value.Name, x.Depth)).ToList();
        ViewBag.Query = q; ViewBag.CategoryFilter = category; ViewBag.AreaFilter = area; ViewBag.StatusFilter = status;
        ViewBag.IsAdmin = (await _users.GetUserAsync(User))?.IsAdmin == true;
        ViewBag.SelectedId = id;
        ViewBag.Selected = id is null ? null : await LoadDetailed(id.Value, ct);
        return View(items.OrderByDescending(x => x.Score ?? -1).ThenBy(x => x.Code, StringComparer.Ordinal).ToList());
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct = default)
    {
        var item = await LoadDetailed(id, ct);
        ViewBag.IsAdmin = (await _users.GetUserAsync(User))?.IsAdmin == true;
        return item is null ? NotFound() : PartialView("_Details", item);
    }

    private Task<RiskItem?> LoadDetailed(int id, CancellationToken ct) =>
        _db.RiskItems.AsNoTracking().Include(r => r.Category).Include(r => r.Areas).ThenInclude(a => a.ClassificationValue)
            .Include(r => r.PlanItems).ThenInclude(p => p.PlanItem).FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<IActionResult> Create(CancellationToken ct)
    {
        var vm = new RiskFormVm { Code = await NextCodeAsync(ct) };
        await LoadOptions(vm, ct);
        return View("Form", vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(RiskFormVm vm, CancellationToken ct)
    {
        await ValidateChoices(vm, null, ct);
        if (!ModelState.IsValid) { await LoadOptions(vm, ct); return View("Form", vm); }

        var item = new RiskItem { Code = await NextCodeAsync(ct) };
        Apply(item, vm);
        _db.RiskItems.Add(item);
        await _db.SaveChangesAsync(ct);
        await RiskLinker.RelinkAsync(_db, ct);
        return RedirectToAction(nameof(Index), new { id = item.Id });
    }

    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var r = await _db.RiskItems.AsNoTracking().Include(x => x.Areas).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return NotFound();
        var vm = new RiskFormVm
        {
            Id = r.Id, Code = r.Code, Title = r.Title, CategoryId = r.CategoryId, AreaIds = r.Areas.Select(a => a.ClassificationValueId).ToList(),
            Facility = r.Facility, FacilityNames = SplitFacilities(r.Facility), Barriers = r.Barriers, Documentation = r.Documentation, Probability = r.Probability, Consequence = r.Consequence,
            ActionsToConsider = r.ActionsToConsider, Responsible = r.Responsible, Deadline = r.Deadline, Status = r.Status, Source = r.Source,
            LastAssessed = r.LastAssessed, Comment = r.Comment,
        };
        await LoadOptions(vm, ct);
        return View("Form", vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, RiskFormVm vm, CancellationToken ct)
    {
        var item = await _db.RiskItems.Include(x => x.Areas).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (item is null) return NotFound();
        vm.Id = id; vm.Code = item.Code;
        await ValidateChoices(vm, item.Facility, ct);
        if (!ModelState.IsValid) { await LoadOptions(vm, ct); return View("Form", vm); }

        Apply(item, vm);
        await _db.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Index), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, AdminOnly]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var item = await _db.RiskItems.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (item is null) return NotFound();
        item.IsDeleted = true; item.DeletedAt = DateTimeOffset.UtcNow;
        item.DeletedByUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        await _db.SaveChangesAsync(ct);
        TempData["Info"] = $"{item.Code} er slettet.";
        return RedirectToAction(nameof(Index));
    }

    private static void Apply(RiskItem item, RiskFormVm vm)
    {
        item.Title = vm.Title.Trim(); item.CategoryId = vm.CategoryId; item.Facility = Clean(string.Join(", ", vm.FacilityNames.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct())); item.Barriers = Clean(vm.Barriers);
        item.Documentation = Clean(vm.Documentation); item.Probability = vm.Probability; item.Consequence = vm.Consequence;
        item.ActionsToConsider = Clean(vm.ActionsToConsider); item.Responsible = Clean(vm.Responsible); item.Deadline = vm.Deadline; item.Status = vm.Status;
        item.Source = Clean(vm.Source); item.LastAssessed = vm.LastAssessed; item.Comment = Clean(vm.Comment);

        var want = vm.AreaIds.Distinct().ToHashSet();
        foreach (var gone in item.Areas.Where(a => !want.Contains(a.ClassificationValueId)).ToList()) item.Areas.Remove(gone);
        foreach (var id in want.Where(id => item.Areas.All(a => a.ClassificationValueId != id))) item.Areas.Add(new RiskArea { ClassificationValueId = id });
    }

    private static List<string> SplitFacilities(string? facility) =>
        (facility ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private async Task ValidateChoices(RiskFormVm vm, string? currentFacility, CancellationToken ct)
    {
        // Names already on the risk stay valid even if they are not in the list (unmatched import values).
        var kept = SplitFacilities(currentFacility);
        var listed = await _db.ClassificationValues.AsNoTracking().Where(v => v.Dimension == ClassificationDimensions.Facility && v.IsActive).Select(v => v.Name).ToListAsync(ct);
        if (vm.FacilityNames.Any(n => !listed.Contains(n) && !kept.Contains(n)))
            ModelState.AddModelError(nameof(vm.Facility), "Velg anlegg fra listen (en administrator legger til nye under «Lister»).");
        if (!RiskLists.Statuses.Contains(vm.Status)) ModelState.AddModelError(nameof(vm.Status), "Ugyldig status.");
        if (vm.CategoryId is { } c && !await _db.ClassificationValues.AnyAsync(v => v.Id == c && v.Dimension == ClassificationDimensions.Category, ct))
            ModelState.AddModelError(nameof(vm.CategoryId), "Ukjent kategori.");
        var ids = vm.AreaIds.Distinct().ToList();
        if (ids.Count > 0 && await _db.ClassificationValues.CountAsync(v => ids.Contains(v.Id) && v.Dimension == ClassificationDimensions.Area, ct) != ids.Count)
            ModelState.AddModelError(nameof(vm.AreaIds), "Ukjent område.");
    }

    private async Task LoadOptions(RiskFormVm vm, CancellationToken ct)
    {
        var values = await _db.ClassificationValues.AsNoTracking().Where(v => v.IsActive || v.Id == vm.CategoryId || vm.AreaIds.Contains(v.Id))
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync(ct);
        var listedFacilities = values.Where(v => v.Dimension == ClassificationDimensions.Facility && v.IsActive).Select(v => v.Name).ToList();
        vm.Facilities = listedFacilities.Select(n => new FacilityOption(n, true))
            .Concat(vm.FacilityNames.Where(n => !listedFacilities.Contains(n)).Distinct().Select(n => new FacilityOption(n, false))).ToList();
        vm.Categories = values.Where(v => v.Dimension == ClassificationDimensions.Category)
            .Select(v => new ClassificationOption(v.Id, v.Name, v.IsActive, 0, false)).ToList();
        var areas = values.Where(v => v.Dimension == ClassificationDimensions.Area).ToList();
        var folders = areas.Where(v => v.ParentId != null).Select(v => v.ParentId!.Value).ToHashSet();
        vm.Areas = ClassificationTree.Flatten(areas).Select(x => new ClassificationOption(x.Value.Id, x.Value.Name, x.Value.IsActive, x.Depth, folders.Contains(x.Value.Id))).ToList();
    }

    /// <summary>Next free R-nnn: one past the highest number ever used (deleted ones included).</summary>
    private async Task<string> NextCodeAsync(CancellationToken ct)
    {
        var codes = await _db.RiskItems.IgnoreQueryFilters().Select(r => r.Code).ToListAsync(ct);
        var max = codes.Select(c => int.TryParse(c.AsSpan(2), out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return $"R-{max + 1:000}";
    }
}
