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
