using Microsoft.AspNetCore.Mvc.Rendering;

namespace SaksAppWeb.Models.ViewModels;

public class MeetingDetailsVm
{
    public Meeting Meeting { get; set; } = null!;

    public IReadOnlyList<MeetingAgendaRowVm> Agenda { get; set; } = Array.Empty<MeetingAgendaRowVm>();

    public List<SelectListItem> OpenCasesToAdd { get; set; } = new();

    public int? SelectedCaseIdToAdd { get; set; }

    /// <summary>The meeting the "development since" window starts at; null when there is none.</summary>
    public Meeting? PreviousMeeting { get; set; }

    /// <summary>
    /// Open cases not yet on this agenda that have case-level events since <see cref="PreviousMeeting"/>.
    /// Empty when there is no previous meeting.
    /// </summary>
    public IReadOnlyList<CaseDevelopmentVm> CasesWithDevelopment { get; set; } = Array.Empty<CaseDevelopmentVm>();
}

public class CaseDevelopmentVm
{
    public int CaseId { get; set; }
    public int CaseNumber { get; set; }
    public string Title { get; set; } = "";

    public int EventCount { get; set; }
    public int AvvikCount { get; set; }
    public int TiltakCount { get; set; }

    /// <summary>Local (configured zone) time of the newest event in the window.</summary>
    public DateTime LatestEventLocal { get; set; }
}

public class MeetingAgendaRowVm
{
    public int MeetingEventLinkId { get; set; }
    public int AgendaOrder { get; set; }

    public int CaseId { get; set; }
    public int CaseNumber { get; set; }
    public string Title { get; set; } = "";

    public string AssigneeDisplay { get; set; } = "";

    public string AgendaTextSnapshot { get; set; } = "";

    public DateOnly? TidsfristOverrideDate { get; set; }
    public string? TidsfristOverrideText { get; set; }
}
