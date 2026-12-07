using System.Globalization;
using CalendarOverlay.Calendar;
using CalendarOverlay.Core;
using CalendarOverlay.Settings;
using Google.Apis.Calendar.v3.Data;

namespace CalendarOverlay.Tests;

/// <summary>The Join button, event filters (blocked-off time, keywords) and locations. Values are placeholders.</summary>
public class JoinFilterLocationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero); // a Friday
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string Link = "https://meet.example.com/abc-defg-hij";

    private static CalendarEvent Ev(string title, double startMin, double endMin, string? link = null,
        bool free = false, string? type = null, string? location = null) =>
        new(title, title, Now.AddMinutes(startMin), Now.AddMinutes(endMin), "Cal", null, "#039be5",
            MeetingLink: link, Location: location, ShownAsFree: free, EventType: type);

    private static OverlayModel View(DisplayOptions o, params CalendarEvent[] events) =>
        OverlayView.Build(events, Now, TimeZoneInfo.Utc, Inv, o);

    // ------------------------------------------------------------ Join button

    [Fact]
    public void Meeting_in_progress_with_a_link_offers_join()
    {
        Assert.Equal(Link, View(new DisplayOptions(), Ev("Standup", -5, 25, Link)).JoinLink);
    }

    [Fact]
    public void Next_meeting_offers_join_only_within_the_join_time()
    {
        var o = new DisplayOptions(JoinMinutes: 10);
        Assert.Equal(Link, View(o, Ev("Standup", 10, 40, Link)).JoinLink);
        Assert.Null(View(o, Ev("Standup", 11, 40, Link)).JoinLink);
    }

    [Fact]
    public void No_link_or_join_turned_off_means_no_button()
    {
        Assert.Null(View(new DisplayOptions(), Ev("Standup", -5, 25)).JoinLink);
        Assert.Null(View(new DisplayOptions(JoinMinutes: 0), Ev("Standup", -5, 25, Link)).JoinLink);
    }

    [Fact]
    public void Join_wins_over_free_time_like_the_heads_up()
    {
        var o = new DisplayOptions(ShowFreeTime: true, JoinMinutes: 10);
        var soon = View(o, Ev("Standup", 5, 35, Link));
        Assert.Equal("Next: Standup · in 5m", soon.Text.ToString());
        Assert.Equal(Link, soon.JoinLink);

        // Without a link it's still free time.
        Assert.Equal("Free for 5m", View(o, Ev("Standup", 5, 35)).Text.ToString());
    }

    [Fact]
    public void Join_is_not_offered_past_the_look_ahead()
    {
        // Local time 23:55: a meeting in 10 minutes is tomorrow, past "today only", though inside the join time.
        var tz = TimeZoneInfo.CreateCustomTimeZone("Late", new TimeSpan(13, 55, 0), "Late", "Late");
        var o = new DisplayOptions(LookAhead: LookAhead.Today, JoinMinutes: 15);
        var v = OverlayView.Build([Ev("Standup", 10, 40, Link)], Now, tz, Inv, o);
        Assert.Equal(OverlayView.NothingToday, v.Text.Label);
        Assert.Null(v.JoinLink);
    }

    // ------------------------------------------------------------ filters

    [Fact]
    public void Hidden_blocks_do_not_count_as_now()
    {
        var o = new DisplayOptions(Filter: new EventFilter(HideFocusTime: true));
        var v = View(o, Ev("Deep work", -30, 90, type: "focusTime"), Ev("Standup", 15, 45));
        Assert.Equal("Next: Standup · in 15m", v.Text.ToString());
    }

    [Theory]
    [InlineData(true, false, false, "Hold", true, null)]
    [InlineData(false, true, false, "Focus", false, "focusTime")]
    [InlineData(false, false, true, "Away", false, "outOfOffice")]
    public void Each_filter_hides_its_kind(bool hideFree, bool hideFocus, bool hideOoo, string title, bool free, string? type)
    {
        var filter = new EventFilter(hideFree, hideFocus, hideOoo);
        Assert.True(filter.Hides(Ev(title, 0, 30, free: free, type: type)));
        Assert.False(EventFilter.None.Hides(Ev(title, 0, 30, free: free, type: type)));
        Assert.False(filter.Hides(Ev("Standup", 0, 30, type: "default")));
    }

    [Fact]
    public void Keywords_match_anywhere_in_the_title_in_any_case()
    {
        var filter = new EventFilter(HiddenKeywords: ["lunch", "Commute"]);
        Assert.True(filter.Hides(Ev("Team LUNCH", 0, 30)));
        Assert.True(filter.Hides(Ev("Morning commute", 0, 30)));
        Assert.False(filter.Hides(Ev("Standup", 0, 30)));
    }

    [Fact]
    public void Keywords_are_tidied()
    {
        Assert.Equal(["Lunch", "Hold"], EventFilter.ParseKeywords(" Lunch, ,Hold, lunch ,"));
        Assert.Empty(EventFilter.ParseKeywords(null));
    }

    [Fact]
    public void The_flyout_uses_the_same_filter()
    {
        var rows = Agenda.Build([Ev("Lunch", 30, 60), Ev("Standup", 60, 90)], Now, TimeZoneInfo.Utc, Inv,
            filter: new EventFilter(HiddenKeywords: ["Lunch"]));
        Assert.Equal(["Standup"], rows.Select(r => r.Title));
    }

    [Fact]
    public void Stored_keywords_and_join_time_are_tidied_and_clamped()
    {
        var s = AppSettings.Parse("""{ "HiddenKeywords": [" Lunch ", "", null, "lunch", "Hold"], "JoinButtonMinutes": 500 }""");
        Assert.Equal(["Lunch", "Hold"], s.HiddenKeywords);
        Assert.Equal(AppSettings.MaxJoinMinutes, s.JoinButtonMinutes);
        Assert.Equal(10, AppSettings.Parse("{}").JoinButtonMinutes);
        Assert.Empty(AppSettings.Parse("""{ "HiddenKeywords": null }""").HiddenKeywords);
    }

    // ------------------------------------------------------------ location

    [Fact]
    public void Flyout_row_has_the_location_on_one_line()
    {
        var rows = Agenda.Build([Ev("Class", 30, 90, location: "Room 101\nMain Building ")], Now, TimeZoneInfo.Utc, Inv);
        Assert.Equal("Room 101, Main Building", Assert.Single(rows).Location);
        Assert.Null(Agenda.Build([Ev("Class", 30, 90, location: "  ")], Now, TimeZoneInfo.Utc, Inv).Single().Location);
    }

    [Fact]
    public void Tooltip_names_the_location()
    {
        var tip = OverlayController.BuildTooltip(new NextSelection(Ev("Class", 30, 90, location: "Room 101")),
            Now, TimeZoneInfo.Utc, Inv);
        Assert.Equal("Class\n10:30 – 11:30 · Cal\nRoom 101", tip);
    }

    [Fact]
    public void Fetch_keeps_location_free_and_type()
    {
        var e = new Event
        {
            Id = "e1", ICalUID = "e1", Summary = "Class", Status = "confirmed",
            Start = new EventDateTime { DateTimeDateTimeOffset = Now },
            End = new EventDateTime { DateTimeDateTimeOffset = Now.AddHours(1) },
            Location = " Room 101 ", Transparency = "transparent", EventType = "focusTime",
        };
        var built = Assert.Single(GoogleCalendarSource.BuildEvents(
            [(new CalendarListEntry { Id = "cal", Summary = "Cal" }, [e])], palette: null));
        Assert.Equal("Room 101", built.Location);
        Assert.True(built.ShownAsFree);
        Assert.Equal("focusTime", built.EventType);
    }
}
