using System.ComponentModel.DataAnnotations;

namespace SaksAppWeb.Models.ViewModels;

public class PlanFormVm
{
    public int Id { get; set; }
    public string Code { get; set; } = "";

    [Required(ErrorMessage = "Skriv hva som skal gjøres."), Display(Name = "Tiltak")]
    public string Title { get; set; } = "";

    public List<int> AreaIds { get; set; } = new();

    [MaxLength(200)] public string? Facility { get; set; }
    [MaxLength(100)] public string? MeasureType { get; set; }
    [MaxLength(50)] public string? PerformedBy { get; set; }
    [MaxLength(100)] public string? Trigger { get; set; }

    [Range(1, 4, ErrorMessage = "Prioritet er 1–4.")] public int? Priority { get; set; }
    [MaxLength(200)] public string? SuggestedSupplier { get; set; }

    [Range(1900, 2200, ErrorMessage = "Ugyldig år.")] public int? LastPerformedYear { get; set; }
    [Range(1, 1000, ErrorMessage = "Intervallet må være minst 1.")] public int? IntervalCount { get; set; }
    public string? IntervalUnit { get; set; }
    [Range(1900, 2200, ErrorMessage = "Ugyldig år.")] public int? NextYear { get; set; }

    [Range(0, 1000000, ErrorMessage = "Ugyldig kostnad.")] public decimal? CostPerTime { get; set; }
    [MaxLength(100)] public string? CostBasis { get; set; }
    [MaxLength(200)] public string? RiskRef { get; set; }

    /// <summary>Plan IDs this item must follow, comma separated (V-012, V-013).</summary>
    public string? DependsOn { get; set; }
    public string? Comment { get; set; }

    public IReadOnlyList<ClassificationOption> Areas { get; set; } = Array.Empty<ClassificationOption>();
    public IReadOnlyList<string> Facilities { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> MeasureTypes { get; set; } = Array.Empty<string>();
}
