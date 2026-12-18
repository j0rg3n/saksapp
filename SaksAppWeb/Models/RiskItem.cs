using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SaksAppWeb.Models;

public static class RiskLists
{
    public const string Open = "Åpen";
    public const string InProgress = "Pågår";
    public const string Closed = "Lukket";
    public static readonly string[] Statuses = [Open, InProgress, Closed];

    public const string High = "Høy";
    public const string Medium = "Middels";
    public const string Low = "Lav";
}

/// <summary>An anticipated avvik, assessed as probability × consequence (SPEC: Risk register).</summary>
public class RiskItem : SoftDeletableEntity
{
    public int Id { get; set; }

    /// <summary>Display ID, e.g. "R-001". Imported as is; new risks get the next number.</summary>
    [MaxLength(20)]
    public string Code { get; set; } = "";

    /// <summary>Hendelse/risiko.</summary>
    [MaxLength(500)]
    public string Title { get; set; } = "";

    /// <summary>Exactly one Kategori: the assessment depends on the kind of harm.</summary>
    public int? CategoryId { get; set; }
    public ClassificationValue? Category { get; set; }

    public ICollection<RiskArea> Areas { get; set; } = new List<RiskArea>();

    [NotMapped]
    public string AreaText => string.Join(", ", Areas.Where(a => a.ClassificationValue != null).Select(a => a.ClassificationValue.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));

    [MaxLength(200)]
    public string? Facility { get; set; }

    public string? Barriers { get; set; }
    public string? Documentation { get; set; }

    /// <summary>1–3, 3 = high.</summary>
    [Range(1, 3)]
    public int? Probability { get; set; }

    /// <summary>1–3, 3 = life and health or major damage.</summary>
    [Range(1, 3)]
    public int? Consequence { get; set; }

    public string? ActionsToConsider { get; set; }

    [MaxLength(200)]
    public string? Responsible { get; set; }

    public DateOnly? Deadline { get; set; }

    [MaxLength(20)]
    public string Status { get; set; } = RiskLists.Open;

    public string? Source { get; set; }
    public DateOnly? LastAssessed { get; set; }
    public string? Comment { get; set; }

    public ICollection<PlanItemRisk> PlanItems { get; set; } = new List<PlanItemRisk>();

    /// <summary>Probability × consequence; null until both are set.</summary>
    [NotMapped]
    public int? Score => Probability is { } p && Consequence is { } c ? p * c : null;

    /// <summary>Derived from the score: 6 or more high, 3 or more medium, otherwise low.</summary>
    [NotMapped]
    public string? Priority => PriorityOf(Score);

    public static string? PriorityOf(int? score) => score switch
    {
        null => null,
        >= 6 => RiskLists.High,
        >= 3 => RiskLists.Medium,
        _ => RiskLists.Low,
    };
}

/// <summary>Risk ↔ Område value; each pair at most once.</summary>
public class RiskArea
{
    public int Id { get; set; }
    public int RiskItemId { get; set; }
    public RiskItem RiskItem { get; set; } = null!;
    public int ClassificationValueId { get; set; }
    public ClassificationValue ClassificationValue { get; set; } = null!;
}

/// <summary>Plan item ↔ risk; each pair at most once.</summary>
public class PlanItemRisk
{
    public int Id { get; set; }
    public int PlanItemId { get; set; }
    public PlanItem PlanItem { get; set; } = null!;
    public int RiskItemId { get; set; }
    public RiskItem RiskItem { get; set; } = null!;
}
