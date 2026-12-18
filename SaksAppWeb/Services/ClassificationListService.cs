using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

public record ClassificationValueRow(ClassificationValue Value, int UsedBy);

/// <summary>
/// Admin management of the Område / Anlegg / Kategori lists. Values are never deleted: an event keeps its
/// value even after it is deactivated, and renaming changes the name everywhere because events refer to the ID.
/// </summary>
public class ClassificationListService
{
    public const int MaxNameLength = 200;

    private readonly ApplicationDbContext _db;

    public ClassificationListService(ApplicationDbContext db) => _db = db;

    public async Task<Dictionary<string, List<ClassificationValueRow>>> ListAsync(CancellationToken ct = default)
    {
        var values = await _db.ClassificationValues.AsNoTracking()
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync(ct);
        var usage = await _db.CaseEventClassifications.AsNoTracking()
            .GroupBy(c => c.ClassificationValueId)
            .Select(g => new { g.Key, N = g.Select(c => c.CaseEventId).Distinct().Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);

        return ClassificationDimensions.All.ToDictionary(
            d => d,
            d => values.Where(v => v.Dimension == d)
                .Select(v => new ClassificationValueRow(v, usage.GetValueOrDefault(v.Id)))
                .ToList());
    }

    public async Task<WorkflowResult> AddAsync(string dimension, string? name, CancellationToken ct = default)
    {
        if (!ClassificationDimensions.All.Contains(dimension)) return WorkflowResult.Fail("Ukjent liste.");
        var check = await ValidateNameAsync(dimension, name, null, ct);
        if (!check.Ok) return check;

        var max = await _db.ClassificationValues.Where(v => v.Dimension == dimension)
            .Select(v => (int?)v.SortOrder).MaxAsync(ct) ?? 0;
        _db.ClassificationValues.Add(new ClassificationValue { Dimension = dimension, Name = name!.Trim(), SortOrder = max + 1 });
        await _db.SaveChangesAsync(ct);
        return WorkflowResult.Success;
    }

    public async Task<WorkflowResult> RenameAsync(int id, string? name, CancellationToken ct = default)
    {
        var value = await _db.ClassificationValues.FindAsync([id], ct);
        if (value is null) return WorkflowResult.Fail("Verdien finnes ikke.");
        var check = await ValidateNameAsync(value.Dimension, name, id, ct);
        if (!check.Ok) return check;

        value.Name = name!.Trim();
        await _db.SaveChangesAsync(ct);
        return WorkflowResult.Success;
    }

    public async Task<WorkflowResult> SetActiveAsync(int id, bool active, CancellationToken ct = default)
    {
        var value = await _db.ClassificationValues.FindAsync([id], ct);
        if (value is null) return WorkflowResult.Fail("Verdien finnes ikke.");
        value.IsActive = active;
        await _db.SaveChangesAsync(ct);
        return WorkflowResult.Success;
    }

    /// <summary>Moves a value one step up (<paramref name="delta"/> −1) or down (+1) within its list.</summary>
    public async Task<WorkflowResult> MoveAsync(int id, int delta, CancellationToken ct = default)
    {
        var value = await _db.ClassificationValues.FindAsync([id], ct);
        if (value is null) return WorkflowResult.Fail("Verdien finnes ikke.");

        var list = await _db.ClassificationValues.Where(v => v.Dimension == value.Dimension)
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync(ct);
        var index = list.FindIndex(v => v.Id == id);
        var target = index + Math.Sign(delta);
        if (target < 0 || target >= list.Count) return WorkflowResult.Success; // already at the end

        (list[index], list[target]) = (list[target], list[index]);
        for (var i = 0; i < list.Count; i++) list[i].SortOrder = i + 1; // also repairs ties
        await _db.SaveChangesAsync(ct);
        return WorkflowResult.Success;
    }

    private async Task<WorkflowResult> ValidateNameAsync(string dimension, string? name, int? exceptId, CancellationToken ct)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return WorkflowResult.Fail("Navn må fylles ut.");
        if (name.Length > MaxNameLength) return WorkflowResult.Fail($"Navn kan være høyst {MaxNameLength} tegn.");

        // Compared in memory: SQLite's case-insensitive comparison covers ASCII only, not æ, ø, å.
        var existing = await _db.ClassificationValues.Where(v => v.Dimension == dimension && v.Id != exceptId)
            .Select(v => v.Name).ToListAsync(ct);
        return existing.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
            ? WorkflowResult.Fail($"«{name}» finnes allerede i {ClassificationDimensions.Label(dimension)}.")
            : WorkflowResult.Success;
    }
}
