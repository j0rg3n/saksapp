namespace SaksAppWeb.Models.ViewModels;

public class CaseDetailsVm
{
    public BoardCase Case { get; set; } = null!;
    public IReadOnlyDictionary<string, string> UserDisplayById { get; set; }
        = new Dictionary<string, string>();

    public string? AssigneeDisplay { get; set; }

    public IReadOnlyList<CaseTimelineItemVm> Timeline { get; set; } = Array.Empty<CaseTimelineItemVm>();
}

public enum CaseTimelineItemKind
{
    Comment = 1,
    Minutes = 2,
    BoardEvent = 3
}

public enum CaseAttachmentLinkKind
{
    CommentAttachment = 1,
    MinutesEntryAttachment = 2,
    BoardEventAttachment = 3
}

public class CaseAttachmentVm
{
    public CaseAttachmentLinkKind LinkKind { get; set; }

    public int AttachmentId { get; set; }
    public string OriginalFileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }

    public int? LinkId { get; set; }
}

public record LinkedEventSummary(int Id, string Category);

public class CaseTimelineItemVm
{
    public CaseTimelineItemKind Kind { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public long SortId { get; set; }

    // Comment and BoardEvent
    public int? CaseEventId { get; set; }
    public string? CommentText { get; set; }
    public string? CommentAuthorUserId { get; set; }

    // BoardEvent-specific
    public string? EventCategory { get; set; }
    public string? EventStatus { get; set; }
    public DateOnly? EventClosedAt { get; set; }
    public bool EventClosedAtIsEstimate { get; set; }
    public bool EventIsRecurring { get; set; }

    /// <summary>Avvik↔tiltak counterparts of this event.</summary>
    public IReadOnlyList<LinkedEventSummary> LinkedEvents { get; set; } = Array.Empty<LinkedEventSummary>();

    // Multi-case linking (other cases this event is linked to, excluding current case)
    public IReadOnlyList<LinkedCaseSummary> LinkedCases { get; set; } = Array.Empty<LinkedCaseSummary>();

    // Minutes-specific
    public int? MeetingEventLinkId { get; set; }
    public int? MeetingId { get; set; }

    public DateOnly? MeetingDate { get; set; }

    public TimeOnly? MeetingTime { get; set; }
    public int? MeetingYear { get; set; }
    public int? MeetingYearSequenceNumber { get; set; }

    public MeetingCaseOutcome? Outcome { get; set; }
    public string? OfficialNotes { get; set; }
    public string? DecisionText { get; set; }
    public string? FollowUpText { get; set; }

    public List<CaseAttachmentVm> Attachments { get; set; } = new();
}
