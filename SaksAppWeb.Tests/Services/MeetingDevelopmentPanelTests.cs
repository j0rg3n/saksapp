using Microsoft.EntityFrameworkCore;
using Moq;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Services;
using Xunit;

namespace SaksAppWeb.Tests.Services;

/// <summary>
/// "Saker med utvikling siden forrige møte": open cases outside the agenda that have case-level
/// events between the previous meeting and this one. See SPEC.md, Meeting Management.
/// </summary>
public class MeetingDevelopmentPanelTests : IDisposable
{
    private readonly ApplicationDbContext _db;
    private readonly string _dbPath;

    public MeetingDevelopmentPanelTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.db");
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;
        _db = new ApplicationDbContext(options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private MeetingQueryService CreateService(TimeZoneInfo? zone = null)
    {
        var tz = new Mock<IAppTimeZoneProvider>();
        tz.SetupGet(x => x.Local).Returns(zone ?? TimeZoneInfo.Utc);
        return new MeetingQueryService(_db, new TestUserManager(), new Mock<IAuditService>().Object, tz.Object);
    }

    private async Task<Meeting> AddMeeting(DateOnly date, TimeOnly? time, int seq = 1)
    {
        var m = new Meeting { MeetingDate = date, MeetingTime = time, Year = date.Year, YearSequenceNumber = seq };
        _db.Meetings.Add(m);
        await _db.SaveChangesAsync();
        return m;
    }

    private async Task<BoardCase> AddCase(int number, CaseStatus status = CaseStatus.Open)
    {
        var c = new BoardCase { CaseNumber = number, Title = $"Eksempelsak {number}", Status = status };
        _db.BoardCases.Add(c);
        await _db.SaveChangesAsync();
        return c;
    }

    private async Task<CaseEvent> AddEvent(
        BoardCase c, DateTimeOffset at, string category = CaseEventCategories.General,
        bool eventDeleted = false, bool linkDeleted = false)
    {
        var e = new CaseEvent { Category = category, Content = "x", CreatedAt = at, IsDeleted = eventDeleted };
        e.Cases.Add(new CaseEventCase { BoardCaseId = c.Id, IsDeleted = linkDeleted });
        _db.CaseEvents.Add(e);
        await _db.SaveChangesAsync();
        return e;
    }

    private async Task PutOnAgenda(Meeting m, BoardCase c)
    {
        var anchor = new CaseEvent { Category = CaseEventCategories.Meeting, Content = "", CreatedAt = DateTimeOffset.UtcNow };
        anchor.Cases.Add(new CaseEventCase { BoardCaseId = c.Id });
        anchor.MeetingLink = new MeetingEventLink { MeetingId = m.Id, AgendaOrder = 1, AgendaTextSnapshot = c.Title };
        _db.CaseEvents.Add(anchor);
        await _db.SaveChangesAsync();
    }

    private static DateTimeOffset Utc(int y, int mo, int d, int h = 12, int mi = 0) =>
        new(y, mo, d, h, mi, 0, TimeSpan.Zero);

    [Fact]
    public async Task NoPreviousMeeting_ShowsNoPanelAndNoGrouping()
    {
        var meeting = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(18, 0));
        var c = await AddCase(1);
        await AddEvent(c, Utc(2026, 3, 1));

        var vm = await CreateService().GetMeetingWithAgendaAsync(meeting.Id, CancellationToken.None);

        Assert.NotNull(vm);
        Assert.Null(vm.PreviousMeeting);
        Assert.Empty(vm.CasesWithDevelopment);
        Assert.All(vm.OpenCasesToAdd, i => Assert.Null(i.Group));
    }

    [Fact]
    public async Task ListsCaseWithEventsInsideTheWindow_AndCountsCategories()
    {
        await AddMeeting(new DateOnly(2026, 2, 10), new TimeOnly(18, 0), seq: 1);
        var meeting = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(18, 0), seq: 2);
        var c = await AddCase(1);
        await AddEvent(c, Utc(2026, 2, 20));
        await AddEvent(c, Utc(2026, 2, 25), CaseEventCategories.Avvik);
        await AddEvent(c, Utc(2026, 3, 2), CaseEventCategories.Tiltak);

        var vm = await CreateService().GetMeetingWithAgendaAsync(meeting.Id, CancellationToken.None);

        var d = Assert.Single(vm!.CasesWithDevelopment);
        Assert.Equal(c.Id, d.CaseId);
        Assert.Equal(3, d.EventCount);
        Assert.Equal(1, d.AvvikCount);
        Assert.Equal(1, d.TiltakCount);
        Assert.Equal(new DateTime(2026, 3, 2, 12, 0, 0), d.LatestEventLocal);
        Assert.Equal(new DateOnly(2026, 2, 10), vm.PreviousMeeting!.MeetingDate);
    }

    [Fact]
    public async Task IgnoresEventsBeforeThePreviousMeetingAndAfterThisOne()
    {
        await AddMeeting(new DateOnly(2026, 2, 10), new TimeOnly(18, 0), seq: 1);
        var meeting = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(18, 0), seq: 2);
        var before = await AddCase(1);
        var after = await AddCase(2);
        var onStart = await AddCase(3);
        var onEnd = await AddCase(4);
        await AddEvent(before, Utc(2026, 2, 10, 17, 59));
        await AddEvent(after, Utc(2026, 3, 10, 18, 1));
        await AddEvent(onStart, Utc(2026, 2, 10, 18, 0));   // exactly at the previous meeting: already discussed
        await AddEvent(onEnd, Utc(2026, 3, 10, 18, 0));     // exactly at this meeting: still counts

        var vm = await CreateService().GetMeetingWithAgendaAsync(meeting.Id, CancellationToken.None);

        var d = Assert.Single(vm!.CasesWithDevelopment);
        Assert.Equal(onEnd.Id, d.CaseId);
    }

    [Fact]
    public async Task ExcludesAgendaAnchorsDeletedEventsAndDeletedLinks()
    {
        await AddMeeting(new DateOnly(2026, 2, 10), new TimeOnly(18, 0), seq: 1);
        var meeting = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(18, 0), seq: 2);
        var anchorOnly = await AddCase(1);
        var deletedEvent = await AddCase(2);
        var deletedLink = await AddCase(3);
        await AddEvent(anchorOnly, Utc(2026, 3, 1), CaseEventCategories.Meeting);
        await AddEvent(deletedEvent, Utc(2026, 3, 1), eventDeleted: true);
        await AddEvent(deletedLink, Utc(2026, 3, 1), linkDeleted: true);

        var vm = await CreateService().GetMeetingWithAgendaAsync(meeting.Id, CancellationToken.None);

        Assert.Empty(vm!.CasesWithDevelopment);
    }

    [Fact]
    public async Task ExcludesCasesAlreadyOnTheAgendaAndClosedCases()
    {
        await AddMeeting(new DateOnly(2026, 2, 10), new TimeOnly(18, 0), seq: 1);
        var meeting = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(18, 0), seq: 2);
        var scheduled = await AddCase(1);
        var closed = await AddCase(2, CaseStatus.Closed);
        var open = await AddCase(3);
        foreach (var c in new[] { scheduled, closed, open })
            await AddEvent(c, Utc(2026, 3, 1));
        await PutOnAgenda(meeting, scheduled);

        var vm = await CreateService().GetMeetingWithAgendaAsync(meeting.Id, CancellationToken.None);

        var d = Assert.Single(vm!.CasesWithDevelopment);
        Assert.Equal(open.Id, d.CaseId);
    }

    [Fact]
    public async Task PreviousMeeting_IsTheLatestEarlierOne_NotALaterOneOrThisOne()
    {
        await AddMeeting(new DateOnly(2026, 1, 10), new TimeOnly(18, 0), seq: 1);
        var latestEarlier = await AddMeeting(new DateOnly(2026, 2, 10), new TimeOnly(18, 0), seq: 2);
        var meeting = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(18, 0), seq: 3);
        await AddMeeting(new DateOnly(2026, 4, 10), new TimeOnly(18, 0), seq: 4);

        var vm = await CreateService().GetMeetingWithAgendaAsync(meeting.Id, CancellationToken.None);

        Assert.Equal(latestEarlier.Id, vm!.PreviousMeeting!.Id);
    }

    [Fact]
    public async Task TwoMeetingsOnOneDay_AreOrderedByTime()
    {
        var morning = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(9, 0), seq: 1);
        var evening = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(18, 0), seq: 2);

        var vmEvening = await CreateService().GetMeetingWithAgendaAsync(evening.Id, CancellationToken.None);
        var vmMorning = await CreateService().GetMeetingWithAgendaAsync(morning.Id, CancellationToken.None);

        Assert.Equal(morning.Id, vmEvening!.PreviousMeeting!.Id);
        Assert.Null(vmMorning!.PreviousMeeting);
    }

    [Fact]
    public async Task PreviousMeetingWithoutTime_CountsAsEndOfDay()
    {
        await AddMeeting(new DateOnly(2026, 3, 1), time: null, seq: 1);
        var meeting = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(18, 0), seq: 2);
        var sameDay = await AddCase(1);
        var nextDay = await AddCase(2);
        await AddEvent(sameDay, Utc(2026, 3, 1, 18, 0));   // later that day, but the time is unknown
        await AddEvent(nextDay, Utc(2026, 3, 2, 0, 30));

        var vm = await CreateService().GetMeetingWithAgendaAsync(meeting.Id, CancellationToken.None);

        var d = Assert.Single(vm!.CasesWithDevelopment);
        Assert.Equal(nextDay.Id, d.CaseId);
    }

    [Fact]
    public async Task MeetingTimeIsLocalWhileEventsAreUtc()
    {
        var oslo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Oslo");
        await AddMeeting(new DateOnly(2026, 2, 10), new TimeOnly(18, 0), seq: 1);
        // 09:00 in Oslo (UTC+1 in March) is 08:00 UTC.
        var meeting = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(9, 0), seq: 2);
        var early = await AddCase(1);
        var late = await AddCase(2);
        await AddEvent(early, Utc(2026, 3, 10, 7, 30));   // 08:30 local: before the meeting
        await AddEvent(late, Utc(2026, 3, 10, 8, 30));    // 09:30 local: after it

        var vm = await CreateService(oslo).GetMeetingWithAgendaAsync(meeting.Id, CancellationToken.None);

        var d = Assert.Single(vm!.CasesWithDevelopment);
        Assert.Equal(early.Id, d.CaseId);
    }

    [Fact]
    public async Task Dropdown_PutsCasesWithDevelopmentFirstInTheirOwnGroup()
    {
        await AddMeeting(new DateOnly(2026, 2, 10), new TimeOnly(18, 0), seq: 1);
        var meeting = await AddMeeting(new DateOnly(2026, 3, 10), new TimeOnly(18, 0), seq: 2);
        var quiet = await AddCase(1);
        var busy = await AddCase(2);
        await AddEvent(busy, Utc(2026, 3, 1));
        await AddEvent(busy, Utc(2026, 3, 2));

        var vm = await CreateService().GetMeetingWithAgendaAsync(meeting.Id, CancellationToken.None);

        var items = vm!.OpenCasesToAdd;
        Assert.Equal(2, items.Count);
        Assert.Equal(busy.Id.ToString(), items[0].Value);
        Assert.Equal("Med utvikling siden forrige møte", items[0].Group!.Name);
        Assert.Contains("2 nye hendelser", items[0].Text);
        Assert.Equal(quiet.Id.ToString(), items[1].Value);
        Assert.Equal("Øvrige åpne saker", items[1].Group!.Name);
        Assert.DoesNotContain("hendelse", items[1].Text);
    }
}
