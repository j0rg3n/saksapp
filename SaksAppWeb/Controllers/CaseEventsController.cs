using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Models.ViewModels;
using SaksAppWeb.Services;

namespace SaksAppWeb.Controllers;

[Authorize]
public class CaseEventsController : Controller
{
    private static readonly string[] EditableCategories = CaseEventCategories.Writable;

    private static readonly Dictionary<string, string> CategoryLabels = new()
    {
        [CaseEventCategories.Avvik] = "Avvik",
        [CaseEventCategories.Tiltak] = "Tiltak",
        [CaseEventCategories.General] = "Generelt",
        [CaseEventCategories.LegacyComment] = "Saksmerknad"
    };

    private readonly ApplicationDbContext _db;
    private readonly IAuditService _audit;
    private readonly IUserDisplayService _userDisplay;

    public CaseEventsController(
        ApplicationDbContext db,
        IAuditService audit,
        IUserDisplayService userDisplay)
    {
        _db = db;
        _audit = audit;
        _userDisplay = userDisplay;
    }

    [HttpGet]
    public async Task<IActionResult> ExportCsv(
        [FromServices] ICaseEventCsvExportService exporter,
        CancellationToken ct)
    {
        var bytes = await exporter.ExportAvvikAndTiltakAsync(ct);
        var fileName = $"avvik-tiltak-{DateTime.Now:yyyy-MM-dd}.csv";
        return File(bytes, "text/csv; charset=utf-8", fileName);
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? category, CancellationToken ct)
    {
        var q = _db.CaseEvents.AsNoTracking()
            .Include(x => x.Cases).ThenInclude(x => x.BoardCase)
            .Where(x => x.Category != CaseEventCategories.Meeting);

        if (!string.IsNullOrWhiteSpace(category))
            q = q.Where(x => x.Category == category);

        var events = (await q.ToListAsync(ct))
            .OrderByDescending(x => x.CreatedAt)
            .ToList();

        var authorIds = events
            .Select(x => x.CreatedByUserId)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .ToList()!;

        var displayById = await _userDisplay.GetDisplayNamesAsync(authorIds, ct);

        var rows = events.Select(e => new CaseEventRowVm
        {
            Id = e.Id,
            CreatedAt = e.CreatedAt,
            Category = e.Category,
            Content = e.Content,
            LinkedCases = e.Cases
                .Where(x => !x.IsDeleted)
                .OrderBy(x => x.BoardCase.CaseNumber)
                .Select(x => new LinkedCaseSummary(x.BoardCase.Id, x.BoardCase.CaseNumber, x.BoardCase.Title, x.BoardCase.Theme))
                .ToList(),
            AuthorDisplay = e.CreatedByUserId is not null && displayById.TryGetValue(e.CreatedByUserId, out var d) ? d : e.CreatedByUserId,
            IsEditable = EditableCategories.Contains(e.Category)
        }).ToList();

        return View(new CaseEventIndexVm { Events = rows, CategoryFilter = category });
    }

    [HttpGet]
    public IActionResult Create(string? category)
    {
        return View(new CaseEventCreateVm { Category = category ?? CaseEventCategories.Avvik });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CaseEventCreateVm vm, CancellationToken ct)
    {
        if (!EditableCategories.Contains(vm.Category))
            ModelState.AddModelError(nameof(vm.Category), "Ugyldig kategori.");

        if (!ModelState.IsValid)
            return View(vm);

        var entity = new CaseEvent
        {
            Category = vm.Category,
            Content = vm.Content.Trim(),
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)
        };

        _db.CaseEvents.Add(entity);
        await _db.SaveChangesAsync(ct);

        var linkedCaseNumbers = ParseCaseNumbers(vm.CaseNumbers);
        if (linkedCaseNumbers.Count > 0)
        {
            var cases = await _db.BoardCases
                .Where(x => linkedCaseNumbers.Contains(x.CaseNumber))
                .ToListAsync(ct);

            foreach (var c in cases)
                _db.CaseEventCases.Add(new CaseEventCase { CaseEventId = entity.Id, BoardCaseId = c.Id });

            await _db.SaveChangesAsync(ct);
        }

        await _audit.LogAsync(
            AuditAction.Create,
            nameof(CaseEvent),
            entity.Id.ToString(),
            before: null,
            after: new { entity.Id, entity.Category, entity.Content, entity.CreatedAt },
            ct: ct);

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var ev = await _db.CaseEvents.AsNoTracking()
            .Include(x => x.Cases).ThenInclude(x => x.BoardCase)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (ev is null) return NotFound();

        var caseNumbers = ev.Cases
            .Where(x => !x.IsDeleted)
            .Select(x => x.BoardCase.CaseNumber.ToString())
            .ToList();

        var attachments = await _db.CaseEventAttachments.AsNoTracking()
            .Where(x => x.CaseEventId == id)
            .Join(_db.Attachments.AsNoTracking(),
                link => link.AttachmentId,
                att => att.Id,
                (link, att) => new CaseEventAttachmentVm
                {
                    LinkId = link.Id,
                    AttachmentId = att.Id,
                    OriginalFileName = att.OriginalFileName,
                    ContentType = att.ContentType,
                    SizeBytes = att.SizeBytes
                })
            .OrderByDescending(x => x.AttachmentId)
            .ToListAsync(ct);

        return View(new CaseEventEditVm
        {
            Id = ev.Id,
            Category = ev.Category,
            Content = ev.Content,
            CaseNumbers = string.Join(", ", caseNumbers),
            Attachments = attachments
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(CaseEventEditVm vm, CancellationToken ct)
    {
        if (!EditableCategories.Contains(vm.Category))
            ModelState.AddModelError(nameof(vm.Category), "Ugyldig kategori.");

        if (!ModelState.IsValid)
            return View(vm);

        var entity = await _db.CaseEvents
            .Include(x => x.Cases)
            .FirstOrDefaultAsync(x => x.Id == vm.Id, ct);

        if (entity is null) return NotFound();

        var before = new { entity.Category, entity.Content };

        entity.Category = vm.Category;
        entity.Content = vm.Content.Trim();

        // Replace case links
        var existingLinks = entity.Cases.Where(x => !x.IsDeleted).ToList();
        foreach (var link in existingLinks)
        {
            link.IsDeleted = true;
            link.DeletedAt = DateTimeOffset.UtcNow;
            link.DeletedByUserId = _audit.GetActorUserId();
        }

        var newCaseNumbers = ParseCaseNumbers(vm.CaseNumbers);
        if (newCaseNumbers.Count > 0)
        {
            var cases = await _db.BoardCases
                .Where(x => newCaseNumbers.Contains(x.CaseNumber))
                .ToListAsync(ct);

            foreach (var c in cases)
            {
                var existing = await _db.CaseEventCases.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.CaseEventId == entity.Id && x.BoardCaseId == c.Id, ct);
                if (existing is not null)
                {
                    existing.IsDeleted = false;
                    existing.DeletedAt = null;
                    existing.DeletedByUserId = null;
                }
                else
                {
                    _db.CaseEventCases.Add(new CaseEventCase { CaseEventId = entity.Id, BoardCaseId = c.Id });
                }
            }
        }

        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync(
            AuditAction.Update,
            nameof(CaseEvent),
            entity.Id.ToString(),
            before,
            after: new { entity.Category, entity.Content },
            ct: ct);

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SoftDelete(int id, CancellationToken ct)
    {
        var entity = await _db.CaseEvents.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null) return NotFound();

        var before = new { entity.Id, entity.IsDeleted, entity.DeletedAt, entity.DeletedByUserId };

        entity.IsDeleted = true;
        entity.DeletedAt = DateTimeOffset.UtcNow;
        entity.DeletedByUserId = _audit.GetActorUserId();

        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync(
            AuditAction.SoftDelete,
            nameof(CaseEvent),
            entity.Id.ToString(),
            before,
            after: new { entity.Id, entity.IsDeleted, entity.DeletedAt, entity.DeletedByUserId },
            ct: ct);

        return RedirectToAction(nameof(Index));
    }

    public static List<int> ParseCaseNumbers(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return new List<int>();

        return input
            .Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var n) ? n : (int?)null)
            .Where(n => n.HasValue)
            .Select(n => n!.Value)
            .Distinct()
            .ToList();
    }

    public static string CategoryLabel(string category) =>
        CategoryLabels.TryGetValue(category, out var label) ? label : category;

    private static readonly long MaxUploadBytes = 10 * 1024 * 1024;

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadAttachment(int id, IFormFile file, CancellationToken ct)
    {
        var ev = await _db.CaseEvents.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (ev is null) return NotFound();

        if (file is null || file.Length <= 0)
            return RedirectToAction(nameof(Edit), new { id });

        if (file.Length > MaxUploadBytes)
            return BadRequest($"Filen er for stor. Maks {MaxUploadBytes} bytes.");

        var contentType = file.ContentType ?? "application/octet-stream";
        if (!IsAllowedContentType(contentType))
            return BadRequest("Kun PDF og bildefiler er tillatt.");

        byte[] bytes;
        await using (var ms = new MemoryStream())
        {
            await file.CopyToAsync(ms, ct);
            bytes = ms.ToArray();
        }

        var attachment = new Attachment
        {
            OriginalFileName = Path.GetFileName(file.FileName),
            ContentType = contentType,
            SizeBytes = bytes.LongLength,
            Content = bytes,
            UploadedAt = DateTimeOffset.UtcNow,
            UploadedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? ""
        };

        _db.Attachments.Add(attachment);
        await _db.SaveChangesAsync(ct);

        _db.CaseEventAttachments.Add(new CaseEventAttachment
        {
            CaseEventId = id,
            AttachmentId = attachment.Id
        });
        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync(
            AuditAction.Create,
            nameof(Attachment),
            attachment.Id.ToString(),
            before: null,
            after: new { attachment.Id, attachment.OriginalFileName, attachment.SizeBytes },
            ct: ct);

        return RedirectToAction(nameof(Edit), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveAttachment(int linkId, int eventId, CancellationToken ct)
    {
        var link = await _db.CaseEventAttachments.FirstOrDefaultAsync(x => x.Id == linkId, ct);
        if (link is null) return NotFound();

        link.IsDeleted = true;
        link.DeletedAt = DateTimeOffset.UtcNow;
        link.DeletedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync(
            AuditAction.SoftDelete,
            nameof(CaseEventAttachment),
            link.Id.ToString(),
            before: new { link.Id, link.CaseEventId, link.AttachmentId },
            after: new { link.Id, link.IsDeleted, link.DeletedAt },
            ct: ct);

        return RedirectToAction(nameof(Edit), new { id = eventId });
    }

    private static bool IsAllowedContentType(string contentType) =>
        contentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase)
        || contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
}
