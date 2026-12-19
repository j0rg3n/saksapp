using System.ComponentModel.DataAnnotations;

namespace SaksAppWeb.Models.ViewModels;

public class RiskFormVm
{
    public int Id { get; set; }
    public string Code { get; set; } = "";

    [Required(ErrorMessage = "Skriv hva som kan skje."), MaxLength(500)]
    [Display(Name = "Hendelse/risiko")]
    public string Title { get; set; } = "";

    [Required(ErrorMessage = "Velg én kategori.")]
    [Display(Name = "Kategori")]
    public int? CategoryId { get; set; }

    public List<int> AreaIds { get; set; } = new();

    /// <summary>Stored as the names joined with ", " (a risk can concern several facilities).</summary>
    [MaxLength(200)] public string? Facility { get; set; }
    public List<string> FacilityNames { get; set; } = new();
    public string? Barriers { get; set; }
    public string? Documentation { get; set; }

    [Range(1, 3, ErrorMessage = "Sannsynlighet er 1–3.")] public int? Probability { get; set; }
    [Range(1, 3, ErrorMessage = "Konsekvens er 1–3.")] public int? Consequence { get; set; }

    public string? ActionsToConsider { get; set; }
    [MaxLength(200)] public string? Responsible { get; set; }
    public DateOnly? Deadline { get; set; }

    [Required] public string Status { get; set; } = RiskLists.Open;
    public string? Source { get; set; }
    public DateOnly? LastAssessed { get; set; }
    public string? Comment { get; set; }

    public IReadOnlyList<FacilityOption> Facilities { get; set; } = Array.Empty<FacilityOption>();
    public IReadOnlyList<ClassificationOption> Categories { get; set; } = Array.Empty<ClassificationOption>();
    public IReadOnlyList<ClassificationOption> Areas { get; set; } = Array.Empty<ClassificationOption>();
}

public record FacilityOption(string Name, bool InList);
