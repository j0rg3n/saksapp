using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

public enum LinkResult { Linked, AlreadyLinked, NotFound, NotAvvikTiltakPair }

public record WorkflowResult(bool Ok, string? Error = null)
{
    public static WorkflowResult Success { get; } = new(true);
    public static WorkflowResult Fail(string error) => new(false, error);
}

/// <summary>Avvik status and avvik–tiltak pairing rules (SPEC: HMS Deviation and Measures Log).</summary>
public class CaseEventWorkflowService
{
    private readonly ApplicationDbContext _db;

    public CaseEventWorkflowService(ApplicationDbContext db) => _db = db;

    /// <summary>Closing needs a date, even a best-effort one (flagged as an estimate). Only avvik have a status.</summary>
    public static WorkflowResult Close(CaseEvent e, DateOnly? closedAt, bool isEstimate, string? userId)
    {
        if (e.Category != CaseEventCategories.Avvik)
            return WorkflowResult.Fail("Bare avvik har status.");
        if (closedAt is null)
            return WorkflowResult.Fail("Lukkedato må oppgis for å lukke et avvik (en beste anslag-dato er greit).");

        e.Status = CaseEventStatuses.Closed;
        e.ClosedAt = closedAt;
        e.ClosedAtIsEstimate = isEstimate;
        e.ClosedByUserId = userId;
        return WorkflowResult.Success;
    }

    public static WorkflowResult Reopen(CaseEvent e)
    {
        if (e.Category != CaseEventCategories.Avvik)
            return WorkflowResult.Fail("Bare avvik har status.");
        e.Status = CaseEventStatuses.Open;
        e.ClosedAt = null;
        e.ClosedAtIsEstimate = false;
        e.ClosedByUserId = null;
        return WorkflowResult.Success;
    }

    /// <summary>Someone checked the best-effort closing date: it stays, but is no longer an estimate.</summary>
    public static WorkflowResult ConfirmClosedAt(CaseEvent e)
    {
        if (e.Status != CaseEventStatuses.Closed || e.ClosedAt is null)
            return WorkflowResult.Fail("Avviket er ikke lukket.");
        e.ClosedAtIsEstimate = false;
        return WorkflowResult.Success;
    }

    /// <summary>
    /// Links two events as one (avvik, tiltak) pair, whichever order they are given in. Anything else is
    /// refused; relations between two avvik (or two tiltak) go through a shared case instead.
    /// </summary>
    public async Task<LinkResult> LinkAsync(int firstEventId, int secondEventId, string? userId, CancellationToken ct = default)
    {
        var events = await _db.CaseEvents
            .Where(e => e.Id == firstEventId || e.Id == secondEventId)
            .Select(e => new { e.Id, e.Category })
            .ToListAsync(ct);
        if (firstEventId == secondEventId || events.Count != 2) return LinkResult.NotFound;

        var avvik = events.FirstOrDefault(e => e.Category == CaseEventCategories.Avvik);
        var tiltak = events.FirstOrDefault(e => e.Category == CaseEventCategories.Tiltak);
        if (avvik is null || tiltak is null) return LinkResult.NotAvvikTiltakPair;

        if (await _db.CaseEventRelations.AnyAsync(r => r.AvvikEventId == avvik.Id && r.TiltakEventId == tiltak.Id, ct))
            return LinkResult.AlreadyLinked;

        _db.CaseEventRelations.Add(new CaseEventRelation
        {
            AvvikEventId = avvik.Id, TiltakEventId = tiltak.Id, CreatedByUserId = userId,
        });
        await _db.SaveChangesAsync(ct);
        return LinkResult.Linked;
    }

    public async Task<bool> UnlinkAsync(int firstEventId, int secondEventId, CancellationToken ct = default)
    {
        var rel = await _db.CaseEventRelations.FirstOrDefaultAsync(r =>
            (r.AvvikEventId == firstEventId && r.TiltakEventId == secondEventId) ||
            (r.AvvikEventId == secondEventId && r.TiltakEventId == firstEventId), ct);
        if (rel is null) return false;
        _db.CaseEventRelations.Remove(rel);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>The counterpart events of <paramref name="eventId"/>, from whichever end it is asked.</summary>
    public async Task<List<CaseEvent>> LinkedEventsAsync(int eventId, CancellationToken ct = default)
    {
        var ids = await _db.CaseEventRelations
            .Where(r => r.AvvikEventId == eventId || r.TiltakEventId == eventId)
            .Select(r => r.AvvikEventId == eventId ? r.TiltakEventId : r.AvvikEventId)
            .ToListAsync(ct);
        return await _db.CaseEvents.AsNoTracking().Where(e => ids.Contains(e.Id)).OrderBy(e => e.Id).ToListAsync(ct);
    }

    /// <summary>Closing an avvik with no linked tiltak is allowed but worth a reminder.</summary>
    public async Task<bool> ShouldRemindAboutTiltakAsync(int avvikEventId, CancellationToken ct = default) =>
        !await _db.CaseEventRelations.AnyAsync(r => r.AvvikEventId == avvikEventId, ct);

    /// <summary>Replaces an event's values in one dimension with <paramref name="valueIds"/> (a set).</summary>
    public async Task<WorkflowResult> SetClassificationAsync(int eventId, string dimension, IEnumerable<int> valueIds, CancellationToken ct = default)
    {
        var wanted = valueIds.Distinct().ToHashSet();
        var valid = await _db.ClassificationValues
            .Where(v => v.Dimension == dimension && wanted.Contains(v.Id))
            .Select(v => new { v.Id, v.IsActive })
            .ToListAsync(ct);
        if (valid.Count != wanted.Count) return WorkflowResult.Fail("Ukjent verdi for " + ClassificationDimensions.Label(dimension) + ".");

        var current = await _db.CaseEventClassifications
            .Where(c => c.CaseEventId == eventId && c.ClassificationValue.Dimension == dimension)
            .ToListAsync(ct);

        // Inactive values stay on events that already have them but cannot be newly picked.
        var newlyAdded = wanted.Except(current.Select(c => c.ClassificationValueId)).ToList();
        if (valid.Any(v => !v.IsActive && newlyAdded.Contains(v.Id)))
            return WorkflowResult.Fail("En av verdiene er deaktivert og kan ikke velges.");

        _db.CaseEventClassifications.RemoveRange(current.Where(c => !wanted.Contains(c.ClassificationValueId)));
        foreach (var id in newlyAdded)
            _db.CaseEventClassifications.Add(new CaseEventClassification { CaseEventId = eventId, ClassificationValueId = id });
        await _db.SaveChangesAsync(ct);
        return WorkflowResult.Success;
    }
}
