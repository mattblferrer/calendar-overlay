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
