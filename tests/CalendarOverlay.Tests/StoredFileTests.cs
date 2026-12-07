using CalendarOverlay.Calendar;
using CalendarOverlay.Settings;

namespace CalendarOverlay.Tests;

public class StoredFileTests
{
    [Fact]
    public void Null_excluded_calendars_reads_as_empty()
    {
        var settings = AppSettings.Parse("""{ "RefreshMinutes": 10, "ExcludedCalendarIds": null }""");
        Assert.Empty(settings.ExcludedCalendarIds);
        Assert.Equal(10, settings.RefreshMinutes);
    }

    [Fact]
    public void Empty_settings_object_uses_defaults()
    {
        var settings = AppSettings.Parse("{}");
        Assert.Equal(5, settings.RefreshMinutes);
        Assert.Empty(settings.ExcludedCalendarIds);
        Assert.Equal(5, settings.UpcomingEventCount);
    }

    [Theory]
    [InlineData(8, 8)]
    [InlineData(0, 1)]
    [InlineData(-3, 1)]
    [InlineData(50, 10)]
    public void Hand_edited_event_count_is_pulled_into_range(int stored, int expected)
    {
        var settings = AppSettings.Parse($$"""{ "UpcomingEventCount": {{stored}} }""");
        Assert.Equal(expected, settings.UpcomingEventCount);
    }

    [Fact]
    public void New_settings_default_to_the_old_behavior()
    {
        var s = AppSettings.Parse("{}");
        Assert.Equal(CalendarOverlay.Core.TimeStyle.Countdown, s.TimeStyle);
        Assert.Equal(CalendarOverlay.Core.LookAhead.Any, s.LookAhead);
        Assert.Equal(CalendarOverlay.Core.UnansweredEvents.Show, s.UnansweredEvents);
        Assert.Equal(CalendarOverlay.Core.EventClickAction.OpenInCalendar, s.EventClickAction);
        Assert.Equal(CalendarOverlay.Core.OverlayTheme.System, s.Theme);
        Assert.False(s.ShowFreeTime);
        Assert.Equal(0, s.HeadsUpMinutes);
        Assert.True(s.HideInFullscreen);
        Assert.Equal(12, s.FontSize);
    }

    [Fact]
    public void Enums_are_stored_by_name()
    {
        var s = new AppSettings { LookAhead = CalendarOverlay.Core.LookAhead.Today };
        var json = s.ToJson();
        Assert.Contains("\"LookAhead\": \"Today\"", json);
        Assert.Equal(CalendarOverlay.Core.LookAhead.Today, AppSettings.Parse(json).LookAhead);
    }

    [Fact]
    public void Hand_edited_values_are_pulled_into_range()
    {
        var s = AppSettings.Parse("""
            { "RefreshMinutes": 0, "FontSize": 50, "MaxTitleWidthDip": 5, "HeadsUpMinutes": -2,
              "OffsetDip": -100, "Theme": 9, "LookAhead": "Today" }
            """);
        Assert.Equal(1, s.RefreshMinutes);
        Assert.Equal(16, s.FontSize);
        Assert.Equal(80, s.MaxTitleWidthDip);
        Assert.Equal(0, s.HeadsUpMinutes);
        Assert.Equal(-4, s.OffsetDip);
        Assert.Equal(CalendarOverlay.Core.OverlayTheme.System, s.Theme); // unknown number → default
        Assert.Equal(CalendarOverlay.Core.LookAhead.Today, s.LookAhead);
    }

    [Fact]
    public void Unknown_enum_name_resets_only_that_setting()
    {
        var s = AppSettings.Parse("""{ "LookAhead": "Tomorrow", "TimeStyle": "clock", "RefreshMinutes": 10 }""");
        Assert.Equal(CalendarOverlay.Core.LookAhead.Any, s.LookAhead);
        Assert.Equal(CalendarOverlay.Core.TimeStyle.Clock, s.TimeStyle); // names aren't case-sensitive
        Assert.Equal(10, s.RefreshMinutes);
    }

    [Theory]
    [InlineData("""{ "x": { "y": 1 } }""")]
    [InlineData("""[ "Dark", 2 ]""")]
    [InlineData("true")]
    [InlineData("null")]
    public void Enum_with_the_wrong_kind_of_value_resets_only_that_setting(string themeValue)
    {
        var s = AppSettings.Parse($$"""{ "Theme": {{themeValue}}, "RefreshMinutes": 7, "TimeStyle": "Clock" }""");
        Assert.Equal(CalendarOverlay.Core.OverlayTheme.System, s.Theme);
        Assert.Equal(7, s.RefreshMinutes);
        Assert.Equal(CalendarOverlay.Core.TimeStyle.Clock, s.TimeStyle);
    }

    [Fact]
    public void Cache_from_an_older_version_has_no_calendars()
    {
        var cache = EventCache.Parse("""{ "FetchedAt": "2026-12-04T10:00:00+00:00", "Events": [] }""");
        Assert.NotNull(cache);
        Assert.Empty(cache.Calendars!);
        Assert.Null(cache.AccountEmail);
    }

    [Fact]
    public void Cache_round_trips_calendars_and_account()
    {
        var at = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        var cal = new CalendarInfo("cal1", "Cal", "#039be5", VisibleInGoogle: true, Primary: true);
        var json = System.Text.Json.JsonSerializer.Serialize(new EventCacheData(at, [], [cal], "me@example.com"));
        var cache = EventCache.Parse(json)!;
        Assert.Equal(cal, Assert.Single(cache.Calendars!));
        Assert.Equal("me@example.com", cache.AccountEmail);
    }

    [Fact]
    public void Cached_event_keeps_meeting_link_and_response_state()
    {
        var at = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        var ev = new CalendarEvent("e1", "Class", at, at.AddHours(1), "Cal", null, "#3f51b5", "https://meet.example.com/x", NeedsResponse: true);
        var cache = EventCache.Parse(System.Text.Json.JsonSerializer.Serialize(new EventCacheData(at, [ev])));
        Assert.Equal(ev, Assert.Single(cache!.Events));
    }

    [Fact]
    public void Null_cached_events_read_as_empty()
    {
        var cache = EventCache.Parse("""{ "FetchedAt": "2026-12-04T10:00:00+00:00", "Events": null }""");
        Assert.NotNull(cache);
        Assert.Empty(cache.Events);
    }

    [Fact]
    public void Cache_round_trips()
    {
        var at = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        var ev = new CalendarEvent("e1", "Class", at, at.AddHours(1), "Cal", null, "#3f51b5");
        var json = System.Text.Json.JsonSerializer.Serialize(new EventCacheData(at, [ev]));
        var cache = EventCache.Parse(json);
        Assert.Equal(ev, Assert.Single(cache!.Events));
    }
}
