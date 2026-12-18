using System.ComponentModel.DataAnnotations;

namespace SaksAppWeb.Models;

public static class CaseEventStatuses
{
    public const string Open = "open";
    public const string Closed = "closed";
}

public class CaseEvent : SoftDeletableEntity
{
    public int Id { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [MaxLength(450)]
    public string? CreatedByUserId { get; set; }

    public string Content { get; set; } = "";

    [MaxLength(50)]
    public string Category { get; set; } = CaseEventCategories.General;

    [MaxLength(50)]
    public string? Source { get; set; }

    [MaxLength(200)]
    public string? SourceGroupId { get; set; }

    [MaxLength(200)]
    public string? SourceSenderId { get; set; }

    /// <summary>Avvik only: <see cref="CaseEventStatuses"/>. Null on other categories.</summary>
    [MaxLength(10)]
    public string? Status { get; set; }

    /// <summary>Avvik only: when the deviation was completely solved. Required to close, even as a best-effort date.</summary>
    public DateOnly? ClosedAt { get; set; }

    /// <summary>True while <see cref="ClosedAt"/> is a best-effort date; cleared when someone confirms it.</summary>
    public bool ClosedAtIsEstimate { get; set; }

    [MaxLength(450)]
    public string? ClosedByUserId { get; set; }

    /// <summary>Avvik only: more work remains and the problem is expected to recur (prompt for Årshjul/Vedlikeholdsplan).</summary>
    public bool IsRecurring { get; set; }

    /// <summary>Avvik only: ideas to consider ("Løsninger som bør vurderes"), not commitments.</summary>
    public string? ProposedSolutions { get; set; }

    public ICollection<CaseEventClassification> Classifications { get; set; } = new List<CaseEventClassification>();
    public ICollection<CaseEventRelation> TiltakRelations { get; set; } = new List<CaseEventRelation>();
    public ICollection<CaseEventRelation> AvvikRelations { get; set; } = new List<CaseEventRelation>();

    public ICollection<PlanItemEvent> PlanItems { get; set; } = new List<PlanItemEvent>();
    public ICollection<CaseEventCase> Cases { get; set; } = new List<CaseEventCase>();
    public ICollection<CaseEventAttachment> Attachments { get; set; } = new List<CaseEventAttachment>();
    public MeetingEventLink? MeetingLink { get; set; }
}
