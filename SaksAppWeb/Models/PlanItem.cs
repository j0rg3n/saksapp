using System.ComponentModel.DataAnnotations;

namespace SaksAppWeb.Models;

/// <summary>Fixed lists for plan items. Trigger values each need their own later handling (Årshjul, calendar).</summary>
public static class PlanLists
{
    public static readonly string[] Triggers =
    [
        "Årshjul: Fast",
        "Årshjul: Sjekk av vedlikeholdsplan",
        "Fordeles styremøte i januar",
        "Dugnad 2027",
        "Under arbeid",
        "Initiert av utfører",
        "Ved behov",
        "Kosteplan",
    ];

    public static readonly string[] PerformedBy = ["Leverandør", "Styret", "Dugnad vår", "Dugnad høst", "Andelseier"];

    /// <summary>Cost is not borne by the co-op for these, so they are left out of cost sums.</summary>
    public const string PerformedByOwner = "Andelseier";

    public const string UnitWeeks = "weeks";
    public const string UnitMonths = "months";
    public const string UnitYears = "years";
    public static readonly string[] IntervalUnits = [UnitWeeks, UnitMonths, UnitYears];

    public static string UnitLabel(string? unit, int count) => unit switch
    {
        UnitWeeks => count == 1 ? "uke" : "uker",
        UnitMonths => count == 1 ? "måned" : "måneder",
        _ => "år",
    };
}

/// <summary>One planned maintenance measure, possibly recurring. Not a CaseEvent: events record what happened.</summary>
public class PlanItem : SoftDeletableEntity
{
    public int Id { get; set; }

    /// <summary>Display ID, e.g. "V-001". Imported as is; new items get the next number.</summary>
    [MaxLength(20)]
    public string Code { get; set; } = "";

    /// <summary>Område: one or more values of the Område tree; a folder means everything in it.</summary>
    public ICollection<PlanItemArea> Areas { get; set; } = new List<PlanItemArea>();

    /// <summary>The names of the Område values, for display (needs <see cref="Areas"/> and their values loaded).</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string AreaText => string.Join(", ", Areas.Select(a => a.ClassificationValue?.Name).Where(n => !string.IsNullOrEmpty(n)).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));

    [MaxLength(200)] public string? Facility { get; set; }

    public string Title { get; set; } = "";

    [MaxLength(100)] public string? MeasureType { get; set; }
    [MaxLength(50)] public string? PerformedBy { get; set; }
    [MaxLength(100)] public string? Trigger { get; set; }

    /// <summary>1–4: 4 law or life/health safety, 3 prevents damage, 2 preventive/economic, 1 comfort.</summary>
    public int? Priority { get; set; }

    [MaxLength(200)] public string? SuggestedSupplier { get; set; }
    public string? Comment { get; set; }

    public int? LastPerformedYear { get; set; }

    /// <summary>Interval in <see cref="IntervalUnit"/>s; null = occurs once.</summary>
    public int? IntervalCount { get; set; }
    [MaxLength(10)] public string? IntervalUnit { get; set; }

    public int? NextYear { get; set; }

    /// <summary>Thousand kr per occurrence, in the prices of <see cref="PlanSettings.PriceYear"/>.</summary>
    public decimal? CostPerTime { get; set; }
    [MaxLength(100)] public string? CostBasis { get; set; }

    /// <summary>Risk reference as plain text until the risk register exists.</summary>
    [MaxLength(200)] public string? RiskRef { get; set; }

    /// <summary>The avvik and tiltak events behind this item (many-to-many, visible from both ends).</summary>
    public ICollection<PlanItemEvent> Events { get; set; } = new List<PlanItemEvent>();

    public ICollection<PlanItemRisk> Risks { get; set; } = new List<PlanItemRisk>();

    public ICollection<PlanItemDependency> DependsOn { get; set; } = new List<PlanItemDependency>();
    public ICollection<PlanItemDependency> RequiredBy { get; set; } = new List<PlanItemDependency>();
}

/// <summary>"Må utføres etter": <see cref="PlanItemId"/> must be performed after <see cref="DependsOnPlanItemId"/>.</summary>
public class PlanItemDependency
{
    public int Id { get; set; }
    public int PlanItemId { get; set; }
    public PlanItem PlanItem { get; set; } = null!;
    public int DependsOnPlanItemId { get; set; }
    public PlanItem DependsOnPlanItem { get; set; } = null!;
}

/// <summary>Single row (Id = 1): plan-wide settings.</summary>
public class PlanSettings
{
    public int Id { get; set; } = 1;

    /// <summary>Year whose prices the costs are stated in; the plan is revised once a year.</summary>
    public int PriceYear { get; set; } = DateTime.UtcNow.Year;
}

/// <summary>Plan item ↔ Område value; each pair at most once.</summary>
public class PlanItemArea
{
    public int Id { get; set; }
    public int PlanItemId { get; set; }
    public PlanItem PlanItem { get; set; } = null!;
    public int ClassificationValueId { get; set; }
    public ClassificationValue ClassificationValue { get; set; } = null!;
}

/// <summary>Plan item ↔ avvik/tiltak event; each pair at most once.</summary>
public class PlanItemEvent
{
    public int Id { get; set; }
    public int PlanItemId { get; set; }
    public PlanItem PlanItem { get; set; } = null!;
    public int CaseEventId { get; set; }
    public CaseEvent CaseEvent { get; set; } = null!;
}
