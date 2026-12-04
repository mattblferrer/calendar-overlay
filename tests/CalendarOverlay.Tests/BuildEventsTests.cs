using System.Net;
using CalendarOverlay.Calendar;
using Google.Apis.Calendar.v3.Data;

namespace CalendarOverlay.Tests;

public class BuildEventsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private static CalendarListEntry Cal(string id) => new() { Id = id, Summary = id, BackgroundColor = "#9fe1e7" };

    private static Event Meeting(string uid, DateTimeOffset start, string? selfResponse = null) => new()
    {
        Id = uid + start.ToUnixTimeSeconds(),
        ICalUID = uid,
        Summary = "Standup",
        Status = "confirmed",
        Start = new EventDateTime { DateTimeDateTimeOffset = start },
        End = new EventDateTime { DateTimeDateTimeOffset = start.AddMinutes(30) },
        Attendees = selfResponse is null ? null :
        [
            new EventAttendee { Email = "me@example.com", Self = true, ResponseStatus = selfResponse },
        ],
    };

    private static List<CalendarEvent> Build(params (CalendarListEntry, IList<Event>)[] perCalendar) =>
        GoogleCalendarSource.BuildEvents(perCalendar, palette: null);

    [Fact]
    public void Same_meeting_on_two_calendars_shows_once_from_the_first()
    {
        var events = Build((Cal("Mine"), [Meeting("m1", Start)]), (Cal("Team"), [Meeting("m1", Start)]));
        Assert.Equal("Mine", Assert.Single(events).CalendarName);
    }

    [Fact]
    public void Declined_on_one_calendar_hides_the_copies_on_others()
    {
        var events = Build(
            (Cal("Mine"), [Meeting("m1", Start, "declined")]),
            (Cal("Team"), [Meeting("m1", Start, "accepted")]));
        Assert.Empty(events);
    }

    [Fact]
    public void Declining_one_occurrence_keeps_the_others()
    {
        var events = Build(
            (Cal("Mine"), [Meeting("m1", Start, "declined"), Meeting("m1", Start.AddDays(1), "accepted")]),
            (Cal("Team"), [Meeting("m1", Start), Meeting("m1", Start.AddDays(1))]));
        Assert.Equal(Start.AddDays(1), Assert.Single(events).Start);
    }

    [Fact]
    public void Results_are_sorted_by_start_across_calendars()
    {
        var events = Build(
            (Cal("A"), [Meeting("late", Start.AddHours(2))]),
            (Cal("B"), [Meeting("early", Start)]));
        Assert.Equal([Start, Start.AddHours(2)], events.Select(e => e.Start));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, null, true)]
    [InlineData(HttpStatusCode.Forbidden, "forbidden", true)]
    [InlineData(HttpStatusCode.Forbidden, null, true)]
    [InlineData(HttpStatusCode.Forbidden, "rateLimitExceeded", false)]
    [InlineData(HttpStatusCode.Forbidden, "userRateLimitExceeded", false)]
    [InlineData(HttpStatusCode.Forbidden, "quotaExceeded", false)]
    [InlineData(HttpStatusCode.TooManyRequests, "rateLimitExceeded", false)]
    [InlineData(HttpStatusCode.InternalServerError, null, false)]
    public void Only_unreadable_calendars_are_skipped(HttpStatusCode status, string? reason, bool skipped) =>
        Assert.Equal(skipped, GoogleCalendarSource.IsUnreadableCalendar(status, reason));
}
