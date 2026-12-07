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

    [Fact]
    public void Unanswered_invitation_needs_a_response()
    {
        var e = Assert.Single(Build((Cal("Mine"), [Meeting("m1", Start, "needsAction")])));
        Assert.True(e.NeedsResponse);
    }

    [Theory]
    [InlineData("accepted")]
    [InlineData("tentative")]
    public void Answered_on_another_copy_does_not_need_a_response(string otherCopy)
    {
        var e = Assert.Single(Build(
            (Cal("Mine"), [Meeting("m1", Start, "needsAction")]),
            (Cal("Team"), [Meeting("m1", Start, otherCopy)])));
        Assert.False(e.NeedsResponse);
    }

    [Fact]
    public void Event_without_attendees_needs_no_response()
    {
        Assert.False(Assert.Single(Build((Cal("Mine"), [Meeting("m1", Start)]))).NeedsResponse);
    }

    [Fact]
    public void Meeting_link_from_meet_or_a_conferencing_add_on()
    {
        var meet = Meeting("m1", Start);
        meet.HangoutLink = "https://meet.google.com/aaa-bbbb-ccc";
        var addOn = Meeting("m2", Start.AddHours(1));
        addOn.ConferenceData = new ConferenceData
        {
            EntryPoints =
            [
                new EntryPoint { EntryPointType = "phone", Uri = "tel:+1-555-0100" },
                new EntryPoint { EntryPointType = "video", Uri = "https://zoom.example.com/j/123" },
            ],
        };
        var none = Meeting("m3", Start.AddHours(2));

        var events = Build((Cal("Mine"), [meet, addOn, none]));
        Assert.Equal(["https://meet.google.com/aaa-bbbb-ccc", "https://zoom.example.com/j/123", null], events.Select(e => e.MeetingLink));
    }

    [Fact]
    public void Non_web_meeting_links_are_ignored()
    {
        var e = Meeting("m1", Start);
        e.ConferenceData = new ConferenceData { EntryPoints = [new EntryPoint { EntryPointType = "video", Uri = "file:///C:/x.exe" }] };
        Assert.Null(GoogleCalendarSource.MeetingLink(e));
    }

    [Theory]
    [InlineData(true, false, false, true)]   // visible in Google
    [InlineData(false, false, false, false)] // hidden in Google
    [InlineData(false, true, false, true)]   // hidden, but hidden calendars included
    [InlineData(true, false, true, false)]   // unchecked in Settings
    [InlineData(false, true, true, false)]
    public void Calendar_inclusion(bool visibleInGoogle, bool includeHidden, bool excluded, bool expected)
    {
        var cal = new CalendarInfo("cal1", "Cal", "#039be5", visibleInGoogle, Primary: false);
        Assert.Equal(expected, GoogleCalendarSource.IsIncluded(cal, includeHidden, excluded ? ["cal1"] : []));
    }
}
