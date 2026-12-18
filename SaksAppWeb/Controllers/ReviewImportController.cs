using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using SaksAppWeb.Filters;
using SaksAppWeb.Services;
using System.Security.Claims;

namespace SaksAppWeb.Controllers;

/// <summary>
/// One-time import of the spreadsheet review of avvik and tiltak. Admin only. The uploaded file is kept in memory for
/// a short time between the dry run and the apply step; it is never written to disk.
/// </summary>
[Authorize]
[AdminOnly]
public class ReviewImportController : Controller
{
    public const long MaxUploadBytes = 10L * 1024 * 1024;
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(30);

    private readonly ReviewImportService _import;
    private readonly IMemoryCache _cache;

    public ReviewImportController(ReviewImportService import, IMemoryCache cache)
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

        ReviewSheet sheet;
        try { sheet = Read(bytes, sheetName); }
        catch (XlsxException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Index)); }

        var plan = await _import.PlanAsync(sheet, ct);

        var token = Guid.NewGuid().ToString("N");
        _cache.Set(Key(token), (bytes, string.IsNullOrWhiteSpace(sheetName) ? ReviewSheetParser.DefaultSheetName : sheetName.Trim()), KeepFor);
        ViewBag.Token = token;
        ViewBag.FileName = Path.GetFileName(file.FileName);
        return View("Plan", plan);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Apply(string token, string[]? create, CancellationToken ct)
    {
        if (!_cache.TryGetValue<(byte[] Bytes, string Sheet)>(Key(token), out var stored))
        {
            TempData["Error"] = "Opplastingen er utløpt. Last opp filen på nytt.";
            return RedirectToAction(nameof(Index));
        }

        ReviewSheet sheet;
        try { sheet = Read(stored.Bytes, stored.Sheet); }
        catch (XlsxException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Index)); }

        // "dimension|name" pairs ticked by the admin; names that are not in the sheet are ignored by the service's re-plan.
        var wanted = (create ?? []).Select(c => c.Split('|', 2)).Where(p => p.Length == 2).Select(p => (p[0], p[1]));

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var result = await _import.ApplyAsync(sheet, wanted, userId, ct);
        if (result.Ok) _cache.Remove(Key(token));
        return View("Result", result);
    }

    private static ReviewSheet Read(byte[] bytes, string? sheetName)
    {
        using var ms = new MemoryStream(bytes);
        var name = string.IsNullOrWhiteSpace(sheetName) ? ReviewSheetParser.DefaultSheetName : sheetName.Trim();
        return ReviewSheetParser.Parse(XlsxReader.ReadSheet(ms, name));
    }

    private string Key(string token) => $"review-import:{User.FindFirstValue(ClaimTypes.NameIdentifier)}:{token}";
}
