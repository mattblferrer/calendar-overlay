using System.Globalization;
using CalendarOverlay.Calendar;
using CalendarOverlay.Core;

namespace CalendarOverlay.Tests;

public class OverlayViewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero); // a Friday
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static CalendarEvent Ev(string title, double startMin, double endMin, bool needsResponse = false, string? color = "#039be5") =>
        new(title, title, Now.AddMinutes(startMin), Now.AddMinutes(endMin), "Cal", null, color, NeedsResponse: needsResponse);

    private static OverlayModel View(DisplayOptions o, params CalendarEvent[] events) => View(o, TimeZoneInfo.Utc, events);

    private static OverlayModel View(DisplayOptions o, TimeZoneInfo tz, params CalendarEvent[] events) =>
        OverlayView.Build(events, Now, tz, Inv, o);

    // ------------------------------------------------------------ time format

    [Fact]
    public void Clock_style_shows_when_the_current_event_ends()
    {
        var v = View(new DisplayOptions(TimeStyle: TimeStyle.Clock), Ev("Class", -35, 25));
        Assert.Equal("Now: Class · until 10:25", v.Text.ToString());
    }

    [Fact]
    public void Clock_style_shows_when_the_next_event_starts_with_a_day_when_not_today()
    {
        var o = new DisplayOptions(TimeStyle: TimeStyle.Clock);
        Assert.Equal("Next: Class · at 11:10", View(o, Ev("Class", 70, 100)).Text.ToString());
        Assert.Equal("Next: Class · at Sat 09:00", View(o, Ev("Class", 23 * 60, 24 * 60)).Text.ToString());
        Assert.Equal("Next: Class · Sun 10:00", View(o, Ev("Class", 48 * 60, 49 * 60)).Text.ToString()); // past 24h: as before
    }

    [Fact]
    public void Countdown_is_the_default()
    {
        Assert.Equal("Next: Class · in 1h 10m", View(new DisplayOptions(), Ev("Class", 70, 100)).Text.ToString());
    }

    // ------------------------------------------------------------ free time

    [Fact]
    public void Free_time_replaces_the_next_event_and_has_no_strip()
    {
        var v = View(new DisplayOptions(ShowFreeTime: true), Ev("Class", 70, 100));
        Assert.Equal("Free for 1h 10m", v.Text.ToString());
        Assert.Null(v.Shown);
        Assert.IsType<NextSelection>(v.Selection); // the tooltip still describes the next event
    }

    [Fact]
    public void Free_time_in_clock_style_and_past_24_hours()
    {
        Assert.Equal("Free until 11:10", View(new DisplayOptions(ShowFreeTime: true, TimeStyle: TimeStyle.Clock), Ev("Class", 70, 100)).Text.ToString());
        Assert.Equal("Free until Sun 10:00", View(new DisplayOptions(ShowFreeTime: true), Ev("Class", 48 * 60, 49 * 60)).Text.ToString());
    }

    [Fact]
    public void Free_time_does_not_apply_while_an_event_is_on()
    {
        var v = View(new DisplayOptions(ShowFreeTime: true), Ev("Class", -10, 20), Ev("Later", 70, 100));
        Assert.Equal("Now: Class · 20m left", v.Text.ToString());
    }

    // ------------------------------------------------------------ heads-up

    [Theory]
    [InlineData(5, 5, true)]    // exactly at the heads-up time
    [InlineData(5, 4.5, true)]
    [InlineData(5, 5.5, false)]
    [InlineData(0, 1, false)]   // off
    public void Heads_up_before_the_next_event(int headsUp, double startsIn, bool expected)
    {
        var v = View(new DisplayOptions(HeadsUpMinutes: headsUp), Ev("Class", startsIn, 60));
        Assert.Equal(expected, v.HeadsUp);
    }

    [Fact]
    public void Heads_up_wins_over_free_time()
    {
        var o = new DisplayOptions(ShowFreeTime: true, HeadsUpMinutes: 5);
        Assert.Equal("Next: Class · in 4m", View(o, Ev("Class", 4, 30)).Text.ToString());
        Assert.Equal("Free for 6m", View(o, Ev("Class", 6, 30)).Text.ToString());
    }

    [Fact]
    public void No_heads_up_while_an_event_is_on()
    {
        var v = View(new DisplayOptions(HeadsUpMinutes: 5), Ev("Now", -10, 20), Ev("Soon", 2, 30));
        Assert.False(v.HeadsUp);
    }

    // ------------------------------------------------------------ look-ahead

    [Fact]
    public void Today_only_hides_tomorrows_event_but_keeps_it_for_the_tooltip()
    {
        var v = View(new DisplayOptions(LookAhead: LookAhead.Today), Ev("Tomorrow", 23 * 60, 24 * 60));
        Assert.Equal(OverlayView.NothingToday, v.Text.ToString());
        Assert.Null(v.Shown);
        Assert.Equal("Tomorrow", Assert.IsType<NextSelection>(v.Selection).Event.Title);
    }

    [Fact]
    public void Today_only_ends_at_local_midnight()
    {
        var plus2 = TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2");
        var o = new DisplayOptions(LookAhead: LookAhead.Today);
        // Local time is 12:00; local midnight is 22:00 UTC.
        Assert.Equal("Next: Late · in 11h 59m", View(o, plus2, Ev("Late", 11 * 60 + 59, 12 * 60 + 30)).Text.ToString());
        Assert.Equal(OverlayView.NothingToday, View(o, plus2, Ev("Midnight", 12 * 60, 12 * 60 + 30)).Text.ToString());
    }

    [Fact]
    public void Next_24_hours()
    {
        var o = new DisplayOptions(LookAhead: LookAhead.Next24Hours);
        Assert.StartsWith("Next: Soon", View(o, Ev("Soon", 24 * 60 - 1, 24 * 60 + 30)).Text.ToString());
        Assert.Equal(OverlayView.NothingIn24Hours, View(o, Ev("Later", 24 * 60, 24 * 60 + 30)).Text.ToString());
    }

    [Fact]
    public void Look_ahead_never_hides_an_event_in_progress()
    {
        var v = View(new DisplayOptions(LookAhead: LookAhead.Today), Ev("Overnight", -60, 30 * 60));
        Assert.StartsWith("Now: Overnight", v.Text.ToString());
    }

    [Fact]
    public void Today_ends_an_hour_later_when_local_midnight_does_not_exist()
    {
        // Clocks jump from 00:00 to 01:00 on Dec 5, so Dec 4 ends at 01:00 summer time (00:00 UTC).
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 12, 5),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 12, 20));
        var tz = TimeZoneInfo.CreateCustomTimeZone("Jump", TimeSpan.Zero, "Jump", "Jump", "Jump+1", [rule]);

        Assert.Equal(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero), OverlayView.LookAheadLimit(LookAhead.Today, Now, tz));
    }

    [Fact]
    public void Any_time_has_no_limit() => Assert.Null(OverlayView.LookAheadLimit(LookAhead.Any, Now, TimeZoneInfo.Utc));

    // ------------------------------------------------------------ unanswered invitations

    [Fact]
    public void Unanswered_hidden_skips_to_the_next_answered_event()
    {
        var v = View(new DisplayOptions(Unanswered: UnansweredEvents.Hide), Ev("Invite", 10, 40, needsResponse: true), Ev("Class", 60, 90));
        Assert.Equal("Class", v.Shown?.Title);
    }

    [Theory]
    [InlineData(UnansweredEvents.Show, false)]
    [InlineData(UnansweredEvents.Dim, true)]
    public void Unanswered_dimmed_or_shown(UnansweredEvents setting, bool dim)
    {
        var v = View(new DisplayOptions(Unanswered: setting), Ev("Invite", 10, 40, needsResponse: true));
        Assert.Equal("Invite", v.Shown?.Title);
        Assert.Equal(dim, v.DimTitle);
    }

    [Fact]
    public void Answered_events_are_never_dimmed()
    {
        Assert.False(View(new DisplayOptions(Unanswered: UnansweredEvents.Dim), Ev("Class", 10, 40)).DimTitle);
    }

    [Fact]
    public void Nothing_upcoming()
    {
        var v = View(new DisplayOptions());
        Assert.Equal("No upcoming events", v.Text.ToString());
        Assert.Null(v.Shown);
    }
}
