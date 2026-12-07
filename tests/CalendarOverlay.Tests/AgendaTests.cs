using System.Globalization;
using CalendarOverlay.Calendar;
using CalendarOverlay.Core;

namespace CalendarOverlay.Tests;

public class AgendaTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero); // a Friday
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static CalendarEvent Ev(string title, double startMin, double endMin, string? color = null) =>
        new(title, title, Now.AddMinutes(startMin), Now.AddMinutes(endMin), "Cal", $"https://example.com/{title}", color);

    private static IReadOnlyList<AgendaRow> Build(params CalendarEvent[] events) =>
        Agenda.Build(events, Now, TimeZoneInfo.Utc, Inv);

    [Fact]
    public void Current_events_come_first_then_next_five()
    {
        var rows = Build(
            Ev("Later1", 60, 90), Ev("Later2", 120, 150), Ev("Later3", 180, 210),
            Ev("Later4", 240, 270), Ev("Later5", 300, 330), Ev("Later6", 360, 390),
            Ev("NowLong", -30, 120), Ev("NowShort", -10, 20),
            Ev("Past", -90, -30));

        Assert.Equal(["NowShort", "NowLong", "Later1", "Later2", "Later3", "Later4", "Later5"], rows.Select(r => r.Title));
        Assert.All(rows.Take(2), r => { Assert.True(r.IsNow); Assert.Equal("Now", r.Relative); });
        Assert.All(rows.Skip(2), r => Assert.False(r.IsNow));
    }

    [Fact]
    public void Boundaries_match_the_selector()
    {
        // Ends exactly now: gone. Starts exactly now: in progress.
        var rows = Build(Ev("Ended", -30, 0), Ev("Starting", 0, 30));
        var row = Assert.Single(rows);
        Assert.Equal("Starting", row.Title);
        Assert.True(row.IsNow);
    }

    [Fact]
    public void Relative_time_only_within_24_hours()
    {
        var rows = Build(Ev("Soon", 25, 55), Ev("Tomorrow", 25 * 60, 26 * 60));
        Assert.Equal("in 25m", rows[0].Relative);
        Assert.Equal("", rows[1].Relative);
    }

    [Fact]
    public void When_text_names_the_day_when_not_today()
    {
        var rows = Build(Ev("Today", 60, 90), Ev("Tomorrow", 24 * 60, 24 * 60 + 30), Ev("Sunday", 48 * 60, 48 * 60 + 30));
        Assert.Equal("11:00 – 11:30", rows[0].When);
        Assert.Equal("Tomorrow, 10:00 – 10:30", rows[1].When);
        Assert.Equal("Sun, 10:00 – 10:30", rows[2].When);
    }

    [Fact]
    public void Overnight_event_shows_end_day()
    {
        var row = Assert.Single(Build(Ev("Overnight", 13 * 60, 23 * 60)));
        Assert.Equal("23:00 – Sat 09:00", row.When);
    }

    [Fact]
    public void Row_carries_color_link_and_cleaned_title()
    {
        var row = Assert.Single(Build(Ev("  ", 30, 60, "#3f51b5")));
        Assert.Equal(DisplayFormatter.UntitledEvent, row.Title);
        Assert.Equal("#3f51b5", row.Color);
        Assert.Equal("https://example.com/  ", row.Link);
        Assert.Equal("Cal", row.CalendarName);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(10)]
    public void Upcoming_count_limits_only_events_not_yet_started(int count)
    {
        var later = Enumerable.Range(1, 12).Select(i => Ev($"Later{i}", i * 60, i * 60 + 30));
        var rows = Agenda.Build([Ev("Now", -10, 20), .. later], Now, TimeZoneInfo.Utc, Inv, count);

        Assert.Equal("Now", rows[0].Title);
        Assert.Equal(Enumerable.Range(1, count).Select(i => $"Later{i}"), rows.Skip(1).Select(r => r.Title));
    }

    [Theory]
    [InlineData(int.MinValue, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(7, 7)]
    [InlineData(10, 10)]
    [InlineData(11, 10)]
    [InlineData(int.MaxValue, 10)]
    public void Upcoming_count_is_clamped_to_the_offered_range(int stored, int expected) =>
        Assert.Equal(expected, Agenda.ClampUpcomingCount(stored));

    private static CalendarEvent Meeting(string title, double startMin, string? meetingLink, bool needsResponse = false) =>
        new(title, title, Now.AddMinutes(startMin), Now.AddMinutes(startMin + 30), "Cal", $"https://example.com/{title}",
            MeetingLink: meetingLink, NeedsResponse: needsResponse);

    [Fact]
    public void Join_meeting_opens_the_meeting_link_when_there_is_one()
    {
        var rows = Agenda.Build([Meeting("Call", 30, "https://meet.example.com/abc"), Meeting("Class", 60, null)],
            Now, TimeZoneInfo.Utc, Inv, clickAction: EventClickAction.JoinMeeting);
        Assert.Equal("https://meet.example.com/abc", rows[0].Link);
        Assert.True(rows[0].OpensMeeting);
        Assert.Equal("https://example.com/Class", rows[1].Link);
        Assert.False(rows[1].OpensMeeting);
    }

    [Fact]
    public void Open_in_calendar_ignores_the_meeting_link()
    {
        var row = Assert.Single(Agenda.Build([Meeting("Call", 30, "https://meet.example.com/abc")], Now, TimeZoneInfo.Utc, Inv));
        Assert.Equal("https://example.com/Call", row.Link);
        Assert.False(row.OpensMeeting);
    }

    [Theory]
    [InlineData(UnansweredEvents.Show, 2, false)]
    [InlineData(UnansweredEvents.Dim, 2, true)]
    [InlineData(UnansweredEvents.Hide, 1, false)]
    public void Unanswered_invitations_follow_the_setting(UnansweredEvents setting, int count, bool firstDimmed)
    {
        var rows = Agenda.Build([Meeting("Invite", 30, null, needsResponse: true), Meeting("Class", 60, null)],
            Now, TimeZoneInfo.Utc, Inv, unanswered: setting);
        Assert.Equal(count, rows.Count);
        Assert.Equal(firstDimmed, rows[0].Dimmed);
        Assert.False(rows[^1].Dimmed);
    }

    [Fact]
    public void Empty_when_nothing_is_coming()
    {
        Assert.Empty(Build());
        Assert.Empty(Build(Ev("Past", -90, -30)));
    }
}
