namespace SaksAppWeb.Models;

/// <summary>
/// Turns a meeting's wall-clock date and optional time into an instant, so it can be compared with
/// CaseEvent.CreatedAt (UTC). Shared by everything that needs "events since the previous meeting"
/// (agenda PDF, the add-case panel) so the boundaries cannot drift apart.
/// </summary>
public static class MeetingTiming
{
    /// <summary>
    /// The instant a meeting starts. When no time is recorded we take the end of the day rather than
    /// an arbitrary hour, so a missing time can never silently drop an event registered later that day.
    /// The local time is resolved through <paramref name="zone"/> (including its DST offset).
    /// </summary>
    public static DateTimeOffset StartOf(DateOnly date, TimeOnly? time, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(time ?? TimeOnly.MaxValue);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    public static DateTimeOffset StartOf(Meeting meeting, TimeZoneInfo zone) =>
        StartOf(meeting.MeetingDate, meeting.MeetingTime, zone);
}
