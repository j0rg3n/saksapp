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
    private readonly CaseEventWorkflowService _workflow;

    public CaseEventsController(
        ApplicationDbContext db,
        IAuditService audit,
        IUserDisplayService userDisplay,
        CaseEventWorkflowService workflow)
    {
        _db = db;
        _audit = audit;
        _userDisplay = userDisplay;
        _workflow = workflow;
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
    public async Task<IActionResult> Index(string? category, string? status, int? area, CancellationToken ct)
    {
        var q = _db.CaseEvents.AsNoTracking()
            .Include(x => x.Cases).ThenInclude(x => x.BoardCase)
            .Include(x => x.Classifications).ThenInclude(x => x.ClassificationValue)
            .Where(x => x.Category != CaseEventCategories.Meeting);

        if (!string.IsNullOrWhiteSpace(category))
            q = q.Where(x => x.Category == category);

        // Status filter, avvik only (tiltak have no status). The avvik view shows open avvik unless told otherwise.
        string? statusFilter = null;
        if (category == CaseEventCategories.Avvik)
        {
            statusFilter = status is "all" or CaseEventStatuses.Closed ? status : CaseEventStatuses.Open;
            if (statusFilter != "all")
                q = q.Where(x => x.Status == statusFilter);
        }

        var areaValues = await _db.ClassificationValues.AsNoTracking()
            .Where(v => v.Dimension == ClassificationDimensions.Area).OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync(ct);
        int? areaFilter = null;
        if (area is { } a && areaValues.Any(v => v.Id == a))
        {
            // A filter on a folder finds everything tagged inside it, and a filter on an area finds items tagged with a folder above it.
            areaFilter = a;
            var related = ClassificationTree.RelatedIds(areaValues, a).ToList();
            q = q.Where(x => x.Classifications.Any(c => related.Contains(c.ClassificationValueId)));
        }

        var events = (await q.ToListAsync(ct))
            .OrderByDescending(x => x.CreatedAt)
            .ToList();

        var authorIds = events
            .Select(x => x.CreatedByUserId)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .ToList()!;

        var displayById = await _userDisplay.GetDisplayNamesAsync(authorIds, ct);

        var eventIds = events.Select(e => e.Id).ToList();
        var relations = await _db.CaseEventRelations.AsNoTracking()
            .Where(r => eventIds.Contains(r.AvvikEventId) || eventIds.Contains(r.TiltakEventId))
            .Select(r => new { r.AvvikEventId, r.TiltakEventId })
            .ToListAsync(ct);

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
            IsEditable = EditableCategories.Contains(e.Category),
            Status = e.Status,
            ClosedAt = e.ClosedAt,
            ClosedAtIsEstimate = e.ClosedAtIsEstimate,
            IsRecurring = e.IsRecurring,
            Classifications = e.Classifications
                .Select(c => c.ClassificationValue)
                .OrderBy(v => ClassificationDimensions.All.ToList().IndexOf(v.Dimension)).ThenBy(v => v.SortOrder)
                .Select(v => new ClassificationTag(v.Dimension, v.Name))
                .ToList(),
            LinkedEvents = relations
                .Where(r => r.AvvikEventId == e.Id || r.TiltakEventId == e.Id)
                .Select(r => r.AvvikEventId == e.Id
                    ? new LinkedEventSummary(r.TiltakEventId, CaseEventCategories.Tiltak)
                    : new LinkedEventSummary(r.AvvikEventId, CaseEventCategories.Avvik))
                .OrderBy(x => x.Id).ToList()
        }).ToList();

        return View(new CaseEventIndexVm { Events = rows, CategoryFilter = category, StatusFilter = statusFilter,
            AreaFilter = areaFilter,
            AreaOptions = ClassificationTree.Flatten(areaValues.Where(v => v.IsActive || v.Id == areaFilter)).Select(x => new AreaFilterOption(x.Value.Id, x.Value.Name, x.Depth)).ToList() });
    }

    [HttpGet]
    public async Task<IActionResult> Create(string? category, CancellationToken ct)
    {
        var vm = new CaseEventCreateVm { Category = category ?? CaseEventCategories.Avvik };
        await LoadOptionsAsync(vm, ct);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CaseEventCreateVm vm, CancellationToken ct)
    {
        if (!EditableCategories.Contains(vm.Category))
            ModelState.AddModelError(nameof(vm.Category), "Ugyldig kategori.");

        if (!ModelState.IsValid)
        {
            await LoadOptionsAsync(vm, ct);
            return View(vm);
        }

        var entity = new CaseEvent
        {
            Category = vm.Category,
            Content = vm.Content.Trim(),
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)
        };
        if (entity.Category == CaseEventCategories.Avvik)
        {
            entity.ProposedSolutions = NullIfBlank(vm.ProposedSolutions);
            entity.IsRecurring = vm.IsRecurring;
        }

        _db.CaseEvents.Add(entity);
        await _db.SaveChangesAsync(ct); // a new avvik starts out open (see ApplicationDbContext)

        var classified = await SaveClassificationAsync(entity, vm, ct);
        if (!classified.Ok) TempData["Error"] = classified.Error;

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
            .Include(x => x.Classifications).ThenInclude(x => x.ClassificationValue)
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

        var vm = new CaseEventEditVm
        {
            Id = ev.Id,
            Category = ev.Category,
            Content = ev.Content,
            CaseNumbers = string.Join(", ", caseNumbers),
            Attachments = attachments,
            ProposedSolutions = ev.ProposedSolutions,
            IsRecurring = ev.IsRecurring,
            Status = ev.Status ?? CaseEventStatuses.Open,
            ClosedAt = ev.ClosedAt,
            ClosedAtIsEstimate = ev.ClosedAtIsEstimate,
            AreaIds = IdsIn(ev, ClassificationDimensions.Area),
            FacilityIds = IdsIn(ev, ClassificationDimensions.Facility),
            CategoryIds = IdsIn(ev, ClassificationDimensions.Category),
        };
        await LoadOptionsAsync(vm, ct);
        await LoadLinksAsync(vm, ev.Category, ct);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(CaseEventEditVm vm, CancellationToken ct)
    {
        if (!EditableCategories.Contains(vm.Category))
            ModelState.AddModelError(nameof(vm.Category), "Ugyldig kategori.");

        var entity = ModelState.IsValid
            ? await _db.CaseEvents.Include(x => x.Cases).FirstOrDefaultAsync(x => x.Id == vm.Id, ct)
            : null;
        if (ModelState.IsValid && entity is null) return NotFound();

        var wasClosed = entity?.Status == CaseEventStatuses.Closed;

        if (entity is not null)
        {
            // A pair is always avvik + tiltak, so a linked event cannot change kind.
            if (entity.Category != vm.Category && await _db.CaseEventRelations.AnyAsync(
                    r => r.AvvikEventId == entity.Id || r.TiltakEventId == entity.Id, ct))
                ModelState.AddModelError(nameof(vm.Category), "Fjern koblingene til avvik/tiltak før hendelsen skifter type.");

            if (vm.Category == CaseEventCategories.Avvik && ModelState.IsValid)
                ApplyAvvikFields(entity, vm);
        }

        if (!ModelState.IsValid)
        {
            await ReloadEditAsync(vm, ct);
            return View(vm);
        }

        entity = entity!;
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

        var classified = await SaveClassificationAsync(entity, vm, ct);
        if (!classified.Ok) TempData["Error"] = classified.Error;

        if (!wasClosed && entity.Status == CaseEventStatuses.Closed &&
            await _workflow.ShouldRemindAboutTiltakAsync(entity.Id, ct))
            TempData["Info"] = "Avviket er lukket uten koblet tiltak. Husk å registrere tiltaket som løste det.";

        await _audit.LogAsync(
            AuditAction.Update,
            nameof(CaseEvent),
            entity.Id.ToString(),
            before,
            after: new { entity.Category, entity.Content, entity.Status, entity.ClosedAt, entity.IsRecurring },
            ct: ct);

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LinkEvent(int id, int otherId, CancellationToken ct)
    {
        var result = await _workflow.LinkAsync(id, otherId, User.FindFirstValue(ClaimTypes.NameIdentifier), ct);
        if (result == LinkResult.NotFound && !await _db.CaseEvents.AnyAsync(e => e.Id == id, ct)) return NotFound();

        switch (result)
        {
            case LinkResult.Linked:
                await _audit.LogAsync(AuditAction.Update, nameof(CaseEvent), id.ToString(), before: null,
                    after: new { LinkedTo = otherId }, reason: "Linked avvik and tiltak", ct: ct);
                break;
            case LinkResult.AlreadyLinked: TempData["Info"] = "Hendelsene er allerede koblet."; break;
            case LinkResult.NotAvvikTiltakPair: TempData["Error"] = "Bare et avvik kan kobles til et tiltak."; break;
            default: TempData["Error"] = "Fant ikke hendelsen som skulle kobles."; break;
        }
        return RedirectToAction(nameof(Edit), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnlinkEvent(int id, int otherId, CancellationToken ct)
    {
        if (!await _db.CaseEvents.AnyAsync(e => e.Id == id, ct)) return NotFound();
        if (await _workflow.UnlinkAsync(id, otherId, ct))
            await _audit.LogAsync(AuditAction.Update, nameof(CaseEvent), id.ToString(), before: new { LinkedTo = otherId },
                after: null, reason: "Unlinked avvik and tiltak", ct: ct);
        return RedirectToAction(nameof(Edit), new { id });
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static List<int> IdsIn(CaseEvent ev, string dimension) => ev.Classifications
        .Where(c => c.ClassificationValue.Dimension == dimension)
        .Select(c => c.ClassificationValueId).ToList();

    /// <summary>Avvik-only fields and status. Closing needs a date; a best-effort date is allowed when flagged.</summary>
    private void ApplyAvvikFields(CaseEvent entity, CaseEventEditVm vm)
    {
        entity.ProposedSolutions = NullIfBlank(vm.ProposedSolutions);
        entity.IsRecurring = vm.IsRecurring;

        var currentlyClosed = entity.Status == CaseEventStatuses.Closed && entity.Category == CaseEventCategories.Avvik;
        if (vm.Status == CaseEventStatuses.Closed)
        {
            if (currentlyClosed && vm.ClosedAt == entity.ClosedAt)
            {
                entity.ClosedAtIsEstimate = vm.ClosedAtIsEstimate; // confirming the date clears the flag
                return;
            }

            var asAvvik = new CaseEvent { Category = CaseEventCategories.Avvik };
            var result = CaseEventWorkflowService.Close(asAvvik, vm.ClosedAt, vm.ClosedAtIsEstimate, User.FindFirstValue(ClaimTypes.NameIdentifier));
            if (!result.Ok)
            {
                ModelState.AddModelError(nameof(vm.ClosedAt), result.Error!);
                return;
            }
            entity.Status = asAvvik.Status;
            entity.ClosedAt = asAvvik.ClosedAt;
            entity.ClosedAtIsEstimate = asAvvik.ClosedAtIsEstimate;
            entity.ClosedByUserId = asAvvik.ClosedByUserId;
        }
        else
        {
            entity.Status = CaseEventStatuses.Open;
            entity.ClosedAt = null;
            entity.ClosedAtIsEstimate = false;
            entity.ClosedByUserId = null;
        }
    }

    private async Task<WorkflowResult> SaveClassificationAsync(CaseEvent entity, CaseEventFormVm vm, CancellationToken ct)
    {
        // Classification applies to avvik and tiltak only.
        var applies = entity.Category is CaseEventCategories.Avvik or CaseEventCategories.Tiltak;
        foreach (var dimension in ClassificationDimensions.All)
        {
            var result = await _workflow.SetClassificationAsync(entity.Id, dimension, applies ? vm.IdsFor(dimension) : [], ct);
            if (!result.Ok) return result;
        }
        return WorkflowResult.Success;
    }

    /// <summary>Active values, plus inactive ones the event already has so they stay visible and can be kept.</summary>
    private async Task LoadOptionsAsync(CaseEventFormVm vm, CancellationToken ct)
    {
        var selected = vm.AreaIds.Concat(vm.FacilityIds).Concat(vm.CategoryIds).ToHashSet();
        var values = await _db.ClassificationValues.AsNoTracking()
            .Where(v => v.IsActive || selected.Contains(v.Id))
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync(ct);
        vm.Options = ClassificationDimensions.All.ToDictionary(
            d => d,
            d =>
            {
                var ofDimension = values.Where(v => v.Dimension == d).ToList();
                var folders = ofDimension.Where(v => v.ParentId != null).Select(v => v.ParentId!.Value).ToHashSet();
                // Område in tree order, indented; the other lists are flat
                return ClassificationTree.Flatten(ofDimension)
                    .Select(x => new ClassificationOption(x.Value.Id, x.Value.Name, x.Value.IsActive, x.Depth, folders.Contains(x.Value.Id)))
                    .ToList();
            });
    }

    private async Task LoadLinksAsync(CaseEventEditVm vm, string category, CancellationToken ct)
    {
        static string Snippet(string content) => content.Length > 80 ? content[..80] + "…" : content;

        var linked = await _workflow.LinkedEventsAsync(vm.Id, ct);
        vm.Linked = linked.Select(e => new LinkedEventRow(e.Id, e.Category, Snippet(e.Content), e.Status)).ToList();

        vm.PlanItems = (await _db.PlanItemEvents.AsNoTracking().Where(l => l.CaseEventId == vm.Id)
                .Select(l => new { l.PlanItem.Id, l.PlanItem.Code, l.PlanItem.Title }).ToListAsync(ct))
            .OrderBy(p => p.Code).Select(p => new PlanItemRef(p.Id, p.Code, p.Title)).ToList();

        var opposite = category == CaseEventCategories.Avvik ? CaseEventCategories.Tiltak
            : category == CaseEventCategories.Tiltak ? CaseEventCategories.Avvik : null;
        if (opposite is null) { vm.LinkCandidates = Array.Empty<LinkedEventRow>(); return; }

        var linkedIds = linked.Select(e => e.Id).ToList();
        var candidates = await _db.CaseEvents.AsNoTracking()
            .Where(e => e.Category == opposite && !linkedIds.Contains(e.Id))
            .OrderByDescending(e => e.Id).Take(500).ToListAsync(ct);
        vm.LinkCandidates = candidates.Select(e => new LinkedEventRow(e.Id, e.Category, Snippet(e.Content), e.Status)).ToList();
    }

    /// <summary>Re-fills the parts of the edit form that are not posted back.</summary>
    private async Task ReloadEditAsync(CaseEventEditVm vm, CancellationToken ct)
    {
        await LoadOptionsAsync(vm, ct);
        var stored = await _db.CaseEvents.AsNoTracking().Where(e => e.Id == vm.Id).Select(e => e.Category).FirstOrDefaultAsync(ct);
        await LoadLinksAsync(vm, stored ?? vm.Category, ct);
        vm.Attachments = await _db.CaseEventAttachments.AsNoTracking()
            .Where(x => x.CaseEventId == vm.Id)
            .Join(_db.Attachments.AsNoTracking(), l => l.AttachmentId, a => a.Id,
                (l, a) => new CaseEventAttachmentVm { LinkId = l.Id, AttachmentId = a.Id, OriginalFileName = a.OriginalFileName, ContentType = a.ContentType, SizeBytes = a.SizeBytes })
            .OrderByDescending(x => x.AttachmentId).ToListAsync(ct);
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
