using CalendarOverlay.Calendar;
using Google.Apis.Calendar.v3.Data;

namespace CalendarOverlay.Tests;

public class EventFilterTests
{
    private static Event Timed(Action<Event>? configure = null)
    {
        var start = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        var e = new Event
        {
            Id = "e1",
            Summary = "Meeting",
            Status = "confirmed",
            Start = new EventDateTime { DateTimeDateTimeOffset = start },
            End = new EventDateTime { DateTimeDateTimeOffset = start.AddHours(1) },
        };
        configure?.Invoke(e);
        return e;
    }

    [Fact]
    public void Timed_confirmed_event_is_shown() => Assert.True(GoogleCalendarSource.ShouldShow(Timed()));

    [Fact]
    public void All_day_event_is_hidden() =>
        Assert.False(GoogleCalendarSource.ShouldShow(Timed(e =>
        {
            e.Start = new EventDateTime { Date = "2026-12-04" };
            e.End = new EventDateTime { Date = "2026-12-05" };
        })));

    [Fact]
    public void Cancelled_event_is_hidden() =>
        Assert.False(GoogleCalendarSource.ShouldShow(Timed(e => e.Status = "cancelled")));

    [Fact]
    public void Declined_invite_is_hidden() =>
        Assert.False(GoogleCalendarSource.ShouldShow(Timed(e => e.Attendees =
        [
            new EventAttendee { Email = "other@example.com", ResponseStatus = "accepted" },
            new EventAttendee { Email = "me@example.com", Self = true, ResponseStatus = "declined" },
        ])));

    [Theory]
    [InlineData("accepted")]
    [InlineData("tentative")]
    [InlineData("needsAction")]
    public void Non_declined_invite_is_shown(string response) =>
        Assert.True(GoogleCalendarSource.ShouldShow(Timed(e => e.Attendees =
        [
            new EventAttendee { Email = "me@example.com", Self = true, ResponseStatus = response },
        ])));

    [Fact]
    public void Someone_else_declining_does_not_hide_it() =>
        Assert.True(GoogleCalendarSource.ShouldShow(Timed(e => e.Attendees =
        [
            new EventAttendee { Email = "other@example.com", ResponseStatus = "declined" },
        ])));

    [Theory]
    [InlineData("workingLocation", false)]
    [InlineData("birthday", false)]
    [InlineData("outOfOffice", true)]
    [InlineData("focusTime", true)]
    [InlineData("default", true)]
    public void Event_types(string type, bool shown) =>
        Assert.Equal(shown, GoogleCalendarSource.ShouldShow(Timed(e => e.EventType = type)));
}
