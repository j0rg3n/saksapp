using System.ComponentModel.DataAnnotations;

namespace SaksAppWeb.Models.ViewModels;

public class CaseEventIndexVm
{
    public IReadOnlyList<CaseEventRowVm> Events { get; set; } = new List<CaseEventRowVm>();
    public string? CategoryFilter { get; set; }

    /// <summary>Avvik view only: "open", "closed" or "all"; null in the other views.</summary>
    public string? StatusFilter { get; set; }

    /// <summary>Område filter (a value or folder id); matches along the tree. Null = no filter.</summary>
    public int? AreaFilter { get; set; }
    public IReadOnlyList<AreaFilterOption> AreaOptions { get; set; } = new List<AreaFilterOption>();
}

public class CaseEventRowVm
{
    public int Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string Category { get; set; } = "";
    public string Content { get; set; } = "";
    public IReadOnlyList<LinkedCaseSummary> LinkedCases { get; set; } = new List<LinkedCaseSummary>();
    public string? AuthorDisplay { get; set; }
    public bool IsEditable { get; set; }

    // Avvik/tiltak
    public string? Status { get; set; }
    public DateOnly? ClosedAt { get; set; }
    public bool ClosedAtIsEstimate { get; set; }
    public bool IsRecurring { get; set; }
    public IReadOnlyList<ClassificationTag> Classifications { get; set; } = new List<ClassificationTag>();
    public IReadOnlyList<LinkedEventSummary> LinkedEvents { get; set; } = new List<LinkedEventSummary>();
}

public record ClassificationTag(string Dimension, string Name);

public record ClassificationOption(int Id, string Name, bool IsActive, int Depth = 0, bool IsFolder = false);

/// <summary>One entry of an Område filter or picker: the value with its depth in the tree.</summary>
public record AreaFilterOption(int Id, string Name, int Depth);

public record PlanItemRef(int Id, string Code, string Title);

public record LinkedEventRow(int Id, string Category, string Snippet, string? Status);

public record LinkedCaseSummary(int Id, int CaseNumber, string Title, string? Theme);

/// <summary>Fields shared by the create and edit forms.</summary>
public abstract class CaseEventFormVm
{
    [Required]
    public string Category { get; set; } = "avvik";

    [Required]
    public string Content { get; set; } = "";

    public string? CaseNumbers { get; set; }

    // Classification: a set per dimension (avvik and tiltak)
    public List<int> AreaIds { get; set; } = new();
    public List<int> FacilityIds { get; set; } = new();
    public List<int> CategoryIds { get; set; } = new();

    // Avvik only
    public string? ProposedSolutions { get; set; }
    public bool IsRecurring { get; set; }

    /// <summary>Pick-lists for the form: active values, plus any inactive value the event already has.</summary>
    public Dictionary<string, List<ClassificationOption>> Options { get; set; } = new();

    public List<int> IdsFor(string dimension) => dimension switch
    {
        ClassificationDimensions.Area => AreaIds,
        ClassificationDimensions.Facility => FacilityIds,
        _ => CategoryIds,
    };

    public string FieldFor(string dimension) => dimension switch
    {
        ClassificationDimensions.Area => nameof(AreaIds),
        ClassificationDimensions.Facility => nameof(FacilityIds),
        _ => nameof(CategoryIds),
    };
}

public class CaseEventCreateVm : CaseEventFormVm
{
}

public class CaseEventEditVm : CaseEventFormVm
{
    public int Id { get; set; }

    /// <summary>Avvik only: "open" or "closed".</summary>
    public string Status { get; set; } = CaseEventStatuses.Open;

    /// <summary>Required when <see cref="Status"/> is closed; a best-effort date is fine if flagged.</summary>
    public DateOnly? ClosedAt { get; set; }
    public bool ClosedAtIsEstimate { get; set; }

    public IReadOnlyList<CaseEventAttachmentVm> Attachments { get; set; } = Array.Empty<CaseEventAttachmentVm>();

    /// <summary>Plan items this event is behind (read-only here; the links are made by the plan import).</summary>
    public IReadOnlyList<PlanItemRef> PlanItems { get; set; } = Array.Empty<PlanItemRef>();

    /// <summary>Avvik↔tiltak counterparts, shown with unlink.</summary>
    public IReadOnlyList<LinkedEventRow> Linked { get; set; } = Array.Empty<LinkedEventRow>();

    /// <summary>Events of the opposite kind that can be linked.</summary>
    public IReadOnlyList<LinkedEventRow> LinkCandidates { get; set; } = Array.Empty<LinkedEventRow>();
}

public class CaseEventAttachmentVm
{
    public int LinkId { get; set; }
    public int AttachmentId { get; set; }
    public string OriginalFileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
}
