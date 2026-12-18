using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using SaksAppWeb.Filters;
using SaksAppWeb.Services;
using System.Security.Claims;

namespace SaksAppWeb.Controllers;

/// <summary>
/// First import of the plan workbook. Admin only. The upload is held in memory between the dry run and the apply
/// step, never written to disk.
/// </summary>
[Authorize]
[AdminOnly]
public class PlanImportController : Controller
{
    public const long MaxUploadBytes = 10L * 1024 * 1024;
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(30);

    private readonly PlanImportService _import;
    private readonly IMemoryCache _cache;

    public PlanImportController(PlanImportService import, IMemoryCache cache)
    {
        _import = import;
        _cache = cache;
    }

    public IActionResult Index() => View();

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(MaxUploadBytes)]
    public async Task<IActionResult> Preview(IFormFile? file, string? sheetName, CancellationToken ct)
    {
        if (file is null || file.Length == 0) { TempData["Error"] = "Velg en .xlsx-fil."; return RedirectToAction(nameof(Index)); }
        if (file.Length > MaxUploadBytes) { TempData["Error"] = "Filen er for stor (maks 10 MB)."; return RedirectToAction(nameof(Index)); }
        if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) { TempData["Error"] = "Filen må være en .xlsx-fil."; return RedirectToAction(nameof(Index)); }

        var bytes = new byte[file.Length];
        await using (var s = file.OpenReadStream()) await s.ReadExactlyAsync(bytes, ct);

        var name = string.IsNullOrWhiteSpace(sheetName) ? PlanSheetParser.DefaultSheetName : sheetName.Trim();
        PlanSheet sheet;
        try { sheet = Read(bytes, name); }
        catch (XlsxException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Index)); }

        var plan = await _import.PlanAsync(sheet, ct);
        var token = Guid.NewGuid().ToString("N");
        _cache.Set(Key(token), (bytes, name), KeepFor);
        ViewBag.Token = token;
        ViewBag.FileName = Path.GetFileName(file.FileName);
        return View("Plan", plan);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Apply(string token, string[]? createAreas, bool overwrite, CancellationToken ct)
    {
        if (!_cache.TryGetValue<(byte[] Bytes, string Sheet)>(Key(token), out var stored))
        {
            TempData["Error"] = "Opplastingen er utløpt. Last opp filen på nytt.";
            return RedirectToAction(nameof(Index));
        }

        PlanSheet sheet;
        try { sheet = Read(stored.Bytes, stored.Sheet); }
        catch (XlsxException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Index)); }

        var result = await _import.ApplyAsync(sheet, createAreas ?? [], overwrite, ct);
        if (result.Ok) _cache.Remove(Key(token));
        return View("Result", result);
    }

    private static PlanSheet Read(byte[] bytes, string sheetName)
    {
        using var ms = new MemoryStream(bytes);
        return PlanSheetParser.Parse(XlsxReader.ReadSheet(ms, sheetName));
    }

    private string Key(string token) => $"plan-import:{User.FindFirstValue(ClaimTypes.NameIdentifier)}:{token}";
}
