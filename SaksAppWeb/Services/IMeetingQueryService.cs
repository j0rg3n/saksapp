using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Models.ViewModels;

namespace SaksAppWeb.Services;

public interface IMeetingQueryService
{
    Task<IReadOnlyList<Meeting>> GetAllMeetingsAsync(CancellationToken ct);
    Task<MeetingDetailsVm?> GetMeetingWithAgendaAsync(int id, CancellationToken ct);
    Task<MeetingMinutesVm?> GetMeetingWithMinutesAsync(int id, CancellationToken ct);
}

public class MeetingQueryService : IMeetingQueryService
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuditService _audit;
    private readonly IAppTimeZoneProvider _timeZone;

    public MeetingQueryService(
        ApplicationDbContext db,
        UserManager<ApplicationUser> userManager,
        IAuditService audit,
        IAppTimeZoneProvider timeZone)
    {
        _db = db;
        _userManager = userManager;
        _audit = audit;
        _timeZone = timeZone;
    }

    public async Task<IReadOnlyList<Meeting>> GetAllMeetingsAsync(CancellationToken ct)
    {
        return await _db.Meetings.AsNoTracking()
            .OrderByDescending(x => x.MeetingDate)
            .ToListAsync(ct);
    }

    public async Task<MeetingDetailsVm?> GetMeetingWithAgendaAsync(int id, CancellationToken ct)
    {
        var meeting = await _db.Meetings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (meeting is null) return null;

        // Load MeetingEventLinks for this meeting, including CaseEvent -> Cases -> BoardCase
        var agendaEntities = await _db.MeetingEventLinks.AsNoTracking()
            .Where(x => x.MeetingId == id)
            .Include(x => x.CaseEvent)
                .ThenInclude(ce => ce.Cases)
                    .ThenInclude(cec => cec.BoardCase)
            .OrderBy(x => x.AgendaOrder)
            .ToListAsync(ct);

        var agendaRows = agendaEntities
            .Select(mel =>
            {
                var cec = mel.CaseEvent.Cases.FirstOrDefault();
                return cec is null ? null : new { mel, cec, boardCase = cec.BoardCase };
            })
            .Where(x => x is not null)
            .Select(x => x!)
            .ToList();

        var assigneeIds = agendaRows
            .Select(x => x.boardCase.AssigneeUserId)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .ToList();

        var userDisplay = await _userManager.Users
            .Where(u => assigneeIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Email, u.UserName })
            .ToDictionaryAsync(x => x.Id, x => x.FullName ?? x.Email ?? x.UserName ?? x.Id, ct);

        var agenda = agendaRows.Select(x => new MeetingAgendaRowVm
        {
            MeetingEventLinkId = x.mel.Id,
            AgendaOrder = x.mel.AgendaOrder,
            CaseId = x.boardCase.Id,
            CaseNumber = x.boardCase.CaseNumber,
            Title = x.boardCase.Title,
            AssigneeDisplay = userDisplay.TryGetValue(x.boardCase.AssigneeUserId ?? "", out var d) ? d : x.boardCase.AssigneeUserId,
            AgendaTextSnapshot = x.mel.AgendaTextSnapshot,
            TidsfristOverrideDate = x.mel.TidsfristOverrideDate,
            TidsfristOverrideText = x.mel.TidsfristOverrideText
        }).ToList();

        var alreadyScheduledCaseIds = agendaRows.Select(x => x.boardCase.Id).Distinct().ToList();

        var openCases = await _db.BoardCases.AsNoTracking()
            .Where(x => x.Status != CaseStatus.Closed)
            .Where(x => !alreadyScheduledCaseIds.Contains(x.Id))
            .OrderByDescending(x => x.Priority)
            .ThenBy(x => x.CaseNumber)
            .Select(x => new { x.Id, x.CaseNumber, x.Title })
            .ToListAsync(ct);

        var previousMeeting = await FindPreviousMeetingAsync(meeting, ct);
        var development = previousMeeting is null
            ? new List<CaseDevelopmentVm>()
            : await GetCasesWithDevelopmentAsync(
                meeting, previousMeeting,
                openCases.ToDictionary(c => c.Id, c => (c.CaseNumber, c.Title)), ct);
        var developmentByCaseId = development.ToDictionary(d => d.CaseId);

        // Cases with development first, in a group of their own, so they stand out in the dropdown.
        // Without a previous meeting there is nothing to compare against, so no grouping.
        var withDevelopmentGroup = new SelectListGroup { Name = "Med utvikling siden forrige møte" };
        var otherGroup = new SelectListGroup { Name = "Øvrige åpne saker" };
        var items = openCases
            .Select(c =>
            {
                developmentByCaseId.TryGetValue(c.Id, out var dev);
                var label = dev is null
                    ? $"#{c.CaseNumber} — {c.Title}"
                    : $"#{c.CaseNumber} — {c.Title} ({dev.EventCount} {(dev.EventCount == 1 ? "ny hendelse" : "nye hendelser")})";
                return new SelectListItem(label, c.Id.ToString())
                {
                    Group = previousMeeting is null ? null : dev is null ? otherGroup : withDevelopmentGroup
                };
            })
            .OrderBy(i => i.Group == withDevelopmentGroup ? 0 : 1) // stable: keeps priority/number order
            .ToList();

        return new MeetingDetailsVm
        {
            Meeting = meeting,
            Agenda = agenda,
            OpenCasesToAdd = items,
            PreviousMeeting = previousMeeting,
            CasesWithDevelopment = development
        };
    }

    /// <summary>
    /// The latest meeting that starts strictly before <paramref name="meeting"/>, or null. Compared by
    /// start instant (a missing time counts as end of day), so two meetings on one day order correctly.
    /// </summary>
    private async Task<Meeting?> FindPreviousMeetingAsync(Meeting meeting, CancellationToken ct)
    {
        var thisStart = MeetingTiming.StartOf(meeting, _timeZone.Local);

        // Meetings are few (a handful a year), so ordering by instant in memory is cheaper than
        // teaching SQLite the time-zone arithmetic.
        var others = await _db.Meetings.AsNoTracking()
            .Where(m => m.Id != meeting.Id)
            .ToListAsync(ct);

        return others
            .Select(m => (Meeting: m, Start: MeetingTiming.StartOf(m, _timeZone.Local)))
            .Where(x => x.Start < thisStart)
            .OrderByDescending(x => x.Start)
            .ThenByDescending(x => x.Meeting.Id)
            .Select(x => x.Meeting)
            .FirstOrDefault();
    }

    /// <summary>
    /// Open, not-yet-scheduled cases with case-level events in (previous meeting, this meeting].
    /// The window and the category set match the agenda PDF's "Historikk siden forrige møte", so
    /// what the panel promises is what the innkalling will then show.
    /// </summary>
    private async Task<List<CaseDevelopmentVm>> GetCasesWithDevelopmentAsync(
        Meeting meeting,
        Meeting previous,
        IReadOnlyDictionary<int, (int CaseNumber, string Title)> candidates,
        CancellationToken ct)
    {
        if (candidates.Count == 0) return new List<CaseDevelopmentVm>();

        var windowStart = MeetingTiming.StartOf(previous, _timeZone.Local);
        var windowEnd = MeetingTiming.StartOf(meeting, _timeZone.Local);
        var candidateIds = candidates.Keys.ToList();

        // Projection only (no Content). The window is applied in memory: DateTimeOffset comparisons
        // are not reliably translated by the SQLite provider, and the agenda PDF does the same.
        var events = await _db.CaseEventCases.AsNoTracking()
            .Where(l => !l.IsDeleted && candidateIds.Contains(l.BoardCaseId))
            .Where(l => !l.CaseEvent.IsDeleted && CaseEventCategories.CaseLevel.Contains(l.CaseEvent.Category))
            .Select(l => new { l.BoardCaseId, l.CaseEvent.CreatedAt, l.CaseEvent.Category })
            .ToListAsync(ct);

        return events
            .Where(e => e.CreatedAt > windowStart && e.CreatedAt <= windowEnd)
            .GroupBy(e => e.BoardCaseId)
            .Select(g => new CaseDevelopmentVm
            {
                CaseId = g.Key,
                CaseNumber = candidates[g.Key].CaseNumber,
                Title = candidates[g.Key].Title,
                EventCount = g.Count(),
                AvvikCount = g.Count(e => e.Category == CaseEventCategories.Avvik),
                TiltakCount = g.Count(e => e.Category == CaseEventCategories.Tiltak),
                LatestEventLocal = TimeZoneInfo.ConvertTime(g.Max(e => e.CreatedAt), _timeZone.Local).DateTime
            })
            .OrderByDescending(d => d.LatestEventLocal)
            .ThenBy(d => d.CaseNumber)
            .ToList();
    }

    public async Task<MeetingMinutesVm?> GetMeetingWithMinutesAsync(int id, CancellationToken ct)
    {
        var meeting = await _db.Meetings.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (meeting is null) return null;

        var minutes = await _db.MeetingMinutes.FirstOrDefaultAsync(x => x.MeetingId == id, ct);
        if (minutes is null)
        {
            minutes = new MeetingMinutes { MeetingId = id };
            _db.MeetingMinutes.Add(minutes);
            await _db.SaveChangesAsync(ct);

            await _audit.LogAsync(
                AuditAction.Create,
                nameof(MeetingMinutes),
                minutes.Id.ToString(),
                before: null,
                after: new { minutes.Id, minutes.MeetingId },
                reason: "Created minutes record",
                ct: ct);
        }

        // Load MeetingEventLinks for this meeting, including CaseEvent -> Cases -> BoardCase
        var links = await _db.MeetingEventLinks.AsNoTracking()
            .Where(x => x.MeetingId == id)
            .Include(x => x.CaseEvent)
                .ThenInclude(ce => ce.Cases)
                    .ThenInclude(cec => cec.BoardCase)
            .OrderBy(x => x.AgendaOrder)
            .ToListAsync(ct);

        var assigneeIds = links
            .SelectMany(mel => mel.CaseEvent.Cases.Select(cec => cec.BoardCase.AssigneeUserId))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .ToList();

        var userDisplay = await _userManager.Users
            .Where(u => assigneeIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Email, u.UserName })
            .ToDictionaryAsync(x => x.Id, x => x.FullName ?? x.Email ?? x.UserName ?? x.Id, ct);

        var caseEventIds = links.Select(x => x.CaseEventId).Distinct().ToList();

        // Load attachments for all case events in one query
        var attachmentRows = caseEventIds.Count == 0
            ? new List<(int CaseEventId, int LinkId, int AttachmentId, string FileName, string ContentType, long SizeBytes)>()
            : await _db.CaseEventAttachments.AsNoTracking()
                .Where(x => caseEventIds.Contains(x.CaseEventId))
                .Join(_db.Attachments.AsNoTracking(),
                    link => link.AttachmentId,
                    att => att.Id,
                    (link, att) => new
                    {
                        link.CaseEventId,
                        LinkId = link.Id,
                        AttachmentId = att.Id,
                        att.OriginalFileName,
                        att.ContentType,
                        att.SizeBytes
                    })
                .OrderByDescending(x => x.AttachmentId)
                .Select(x => new ValueTuple<int, int, int, string, string, long>(
                    x.CaseEventId, x.LinkId, x.AttachmentId, x.OriginalFileName, x.ContentType, x.SizeBytes))
                .ToListAsync(ct);

        var attachmentsByCaseEventId = attachmentRows
            .GroupBy(x => x.Item1)
            .ToDictionary(g => g.Key, g => g.ToList());

        var caseEntries = new List<MeetingMinutesCaseEntryVm>();
        foreach (var mel in links)
        {
            var atts = attachmentsByCaseEventId.TryGetValue(mel.CaseEventId, out var rawAtts) ? rawAtts : new();
            var attachmentVms = atts.Select(a => new MinutesEntryAttachmentVm
            {
                LinkId = a.Item2,
                AttachmentId = a.Item3,
                OriginalFileName = a.Item4,
                ContentType = a.Item5,
                SizeBytes = a.Item6
            }).ToList();

            if (mel.IsEventuelt)
            {
                caseEntries.Add(new MeetingMinutesCaseEntryVm
                {
                    MeetingEventLinkId = mel.Id,
                    CaseEventId = mel.CaseEventId,
                    IsEventuelt = true,
                    Title = mel.CaseEvent.Content,
                    OfficialNotes = mel.OfficialNotes,
                    DecisionText = mel.DecisionText,
                    FollowUpText = mel.FollowUpText,
                    Outcome = mel.Outcome ?? MeetingCaseOutcome.Continue,
                    Attachments = attachmentVms
                });
                continue;
            }

            var cec = mel.CaseEvent.Cases.FirstOrDefault();
            if (cec is null) continue;

            var boardCase = cec.BoardCase;
            caseEntries.Add(new MeetingMinutesCaseEntryVm
            {
                MeetingEventLinkId = mel.Id,
                CaseEventId = mel.CaseEventId,
                BoardCaseId = boardCase.Id,
                CaseNumber = boardCase.CaseNumber,
                Title = boardCase.Title,
                AssigneeDisplay = userDisplay.TryGetValue(boardCase.AssigneeUserId ?? "", out var d) ? d : boardCase.AssigneeUserId,
                OfficialNotes = mel.OfficialNotes,
                DecisionText = mel.DecisionText,
                FollowUpText = mel.FollowUpText,
                Outcome = mel.Outcome ?? MeetingCaseOutcome.Continue,
                Attachments = attachmentVms
            });
        }

        var vm = new MeetingMinutesVm
        {
            MeetingId = meeting.Id,
            MeetingDate = meeting.MeetingDate,
            MeetingTime = meeting.MeetingTime,
            Year = meeting.Year,
            YearSequenceNumber = meeting.YearSequenceNumber,
            Location = meeting.Location,

            AttendanceText = minutes.AttendanceText,
            AbsenceText = minutes.AbsenceText,
            ApprovalOfPreviousMinutesText = minutes.ApprovalOfPreviousMinutesText,
            NextMeetingDate = minutes.NextMeetingDate,
            EventueltText = minutes.EventueltText,

            CaseEntries = caseEntries
        };

        var signed = await _db.MeetingMinutesAttachments.AsNoTracking()
            .Where(x => x.MeetingId == id)
            .Join(_db.Attachments.AsNoTracking(),
                link => link.AttachmentId,
                att => att.Id,
                (link, att) => new SignedMinutesVm
                {
                    AttachmentId = att.Id,
                    OriginalFileName = att.OriginalFileName,
                    SizeBytes = att.SizeBytes
                })
            .OrderByDescending(x => x.AttachmentId)
            .ToListAsync(ct);

        vm.SignedMinutes = signed;

        return vm;
    }
}