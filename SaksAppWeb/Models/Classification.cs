using System.ComponentModel.DataAnnotations;

namespace SaksAppWeb.Models;

/// <summary>The three ways an avvik/tiltak is classified (SPEC: Classification).</summary>
public static class ClassificationDimensions
{
    public const string Area = "area";          // Område: where
    public const string Facility = "facility";  // Anlegg: what facility/system
    public const string Category = "category";  // Kategori: what kind of incident

    public static readonly string[] All = [Area, Facility, Category];

    public static string Label(string dimension) => dimension switch
    {
        Area => "Område",
        Facility => "Anlegg",
        Category => "Kategori",
        _ => dimension,
    };
}

/// <summary>
/// One value in an admin-managed list. Identified by <see cref="Id"/>, so renaming never changes the data on
/// events; values in use are deactivated, never deleted.
/// </summary>
public class ClassificationValue
{
    public int Id { get; set; }

    [MaxLength(20)]
    public string Dimension { get; set; } = ClassificationDimensions.Area;

    [MaxLength(200)]
    public string Name { get; set; } = "";

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>The folder this value sits in. Only Område values form a tree (SPEC: Område is a tree); null = top level.</summary>
    public int? ParentId { get; set; }
    public ClassificationValue? Parent { get; set; }
    public ICollection<ClassificationValue> Children { get; set; } = new List<ClassificationValue>();
}

/// <summary>Tree helpers over a flat list of values of one dimension.</summary>
public static class ClassificationTree
{
    /// <summary>Depth-first order with depth; siblings by sort order. Values whose parent is missing count as top level.</summary>
    public static List<(ClassificationValue Value, int Depth)> Flatten(IEnumerable<ClassificationValue> values)
    {
        var all = values.ToList();
        var ids = all.Select(v => v.Id).ToHashSet();
        var byParent = all.ToLookup(v => v.ParentId is { } p && ids.Contains(p) ? p : (int?)null);
        var result = new List<(ClassificationValue, int)>();
        var seen = new HashSet<int>();
        void Walk(int? parent, int depth)
        {
            foreach (var v in byParent[parent].OrderBy(x => x.SortOrder).ThenBy(x => x.Id))
            {
                if (!seen.Add(v.Id)) continue; // a cycle can never be reached from the top, but never loop on bad data
                result.Add((v, depth));
                Walk(v.Id, depth + 1);
            }
        }
        Walk(null, 0);
        return result;
    }

    /// <summary>The ids of a value, everything inside it and every folder above it: what a filter on the value matches.</summary>
    public static HashSet<int> RelatedIds(IEnumerable<ClassificationValue> values, int id)
    {
        var all = values.ToDictionary(v => v.Id);
        var result = new HashSet<int>();
        if (!all.ContainsKey(id)) return result;

        for (var cur = (int?)id; cur is { } c && all.TryGetValue(c, out var v) && result.Add(c); cur = v.ParentId) { }
        var down = new Queue<int>([id]);
        while (down.Count > 0)
        {
            var parent = down.Dequeue();
            foreach (var child in all.Values.Where(x => x.ParentId == parent))
                if (result.Add(child.Id)) down.Enqueue(child.Id);
        }
        return result;
    }

    /// <summary>"Fellesarealer › Kjeller" for display where the folder matters.</summary>
    public static string Path(IReadOnlyDictionary<int, ClassificationValue> all, ClassificationValue v)
    {
        var parts = new List<string>();
        for (var cur = v; cur is not null && parts.Count < 20; cur = cur.ParentId is { } p && all.TryGetValue(p, out var next) ? next : null)
            parts.Insert(0, cur.Name);
        return string.Join(" › ", parts);
    }
}

/// <summary>Event ↔ value; a set per dimension, so each pair occurs at most once.</summary>
public class CaseEventClassification
{
    public int Id { get; set; }
    public int CaseEventId { get; set; }
    public CaseEvent CaseEvent { get; set; } = null!;
    public int ClassificationValueId { get; set; }
    public ClassificationValue ClassificationValue { get; set; } = null!;
}

/// <summary>
/// One (avvik, tiltak) pair with a fixed direction, stored once and therefore visible from both ends.
/// </summary>
public class CaseEventRelation
{
    public int Id { get; set; }
    public int AvvikEventId { get; set; }
    public CaseEvent AvvikEvent { get; set; } = null!;
    public int TiltakEventId { get; set; }
    public CaseEvent TiltakEvent { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [MaxLength(450)]
    public string? CreatedByUserId { get; set; }
}
