using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaksAppWeb.Filters;
using SaksAppWeb.Models;
using SaksAppWeb.Services;

namespace SaksAppWeb.Controllers;

/// <summary>Admin pages for the Område / Anlegg / Kategori lists used to classify avvik and tiltak.</summary>
[Authorize]
[AdminOnly]
public class ClassificationController : Controller
{
    private readonly ClassificationListService _lists;

    public ClassificationController(ClassificationListService lists) => _lists = lists;

    public async Task<IActionResult> Index(CancellationToken ct = default)
    {
        ViewBag.Lists = await _lists.ListAsync(ct);
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Add(string dimension, string? name, int? parentId, CancellationToken ct = default) =>
        Done(_lists.AddAsync(dimension, name, parentId, ct), dimension);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Reparent(int id, string dimension, int? parentId, CancellationToken ct = default) =>
        Done(_lists.ReparentAsync(id, parentId, ct), dimension);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Rename(int id, string dimension, string? name, CancellationToken ct = default) =>
        Done(_lists.RenameAsync(id, name, ct), dimension);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> SetActive(int id, string dimension, bool active, CancellationToken ct = default) =>
        Done(_lists.SetActiveAsync(id, active, ct), dimension);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Move(int id, string dimension, int delta, CancellationToken ct = default) =>
        Done(_lists.MoveAsync(id, delta, ct), dimension);

    private async Task<IActionResult> Done(Task<WorkflowResult> action, string dimension)
    {
        var result = await action;
        if (!result.Ok) TempData["Error"] = result.Error;
        return RedirectToAction(nameof(Index), null, ClassificationDimensions.All.Contains(dimension) ? dimension : null);
    }
}
