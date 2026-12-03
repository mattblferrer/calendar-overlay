using System.Globalization;
using CalendarOverlay.Calendar;
using CalendarOverlay.Core;

namespace CalendarOverlay.Tests;

public class DisplayFormatterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero); // a Friday
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static CalendarEvent Ev(string title, TimeSpan start, TimeSpan end) =>
        new("id", title, Now + start, Now + end, "Cal", null);

    private static string Fmt(Selection s, bool showOverlap = true) =>
        DisplayFormatter.Format(s, Now, TimeZoneInfo.Utc, Inv, showOverlap).ToString();

    [Theory]
    [InlineData(0, "<1m")]
    [InlineData(59, "<1m")]
    [InlineData(60, "1m")]
    [InlineData(61, "2m")]          // rounds up
    [InlineData(25 * 60, "25m")]
    [InlineData(60 * 60, "1h")]
    [InlineData(70 * 60, "1h 10m")]
    [InlineData(69 * 60 + 1, "1h 10m")]
    [InlineData(119 * 60 + 30, "2h")]
    public void Duration_format(int seconds, string expected) =>
        Assert.Equal(expected, DisplayFormatter.FormatDuration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Current_event()
    {
        var e = Ev("Thesis work", TimeSpan.FromMinutes(-35), TimeSpan.FromMinutes(25));
        Assert.Equal("Now: Thesis work · 25m left", Fmt(new CurrentSelection(e, [])));
    }

    [Fact]
    public void Current_event_with_overlaps()
    {
        var e = Ev("Thesis work", TimeSpan.FromMinutes(-35), TimeSpan.FromMinutes(25));
        var other = Ev("Other", TimeSpan.Zero, TimeSpan.FromHours(1));
        Assert.Equal("Now: Thesis work · 25m left +1", Fmt(new CurrentSelection(e, [other])));
        Assert.Equal("Now: Thesis work · 25m left", Fmt(new CurrentSelection(e, [other]), showOverlap: false));
    }

    [Fact]
    public void Next_event_relative()
    {
        var e = Ev("Class", TimeSpan.FromMinutes(70), TimeSpan.FromMinutes(120));
        Assert.Equal("Next: Class · in 1h 10m", Fmt(new NextSelection(e)));
    }

    [Fact]
    public void Next_event_seconds_away_never_reads_zero()
    {
        var e = Ev("Class", TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(60));
        Assert.Equal("Next: Class · in <1m", Fmt(new NextSelection(e)));
    }

    [Fact]
    public void Next_event_beyond_24h_uses_day_and_time()
    {
        // Friday 10:00 UTC + 3 days -> Monday 09:00 UTC
        var e = Ev("Standup", TimeSpan.FromDays(3) - TimeSpan.FromHours(1), TimeSpan.FromDays(3));
        Assert.Equal("Next: Standup · Mon 09:00", Fmt(new NextSelection(e)));
    }

    [Fact]
    public void Next_event_beyond_24h_respects_time_zone()
    {
        var tz = TimeZoneInfo.CreateCustomTimeZone("Minus8", TimeSpan.FromHours(-8), "Minus8", "Minus8");
        var e = Ev("Standup", TimeSpan.FromDays(3) - TimeSpan.FromHours(1), TimeSpan.FromDays(3));
        var text = DisplayFormatter.Format(new NextSelection(e), Now, tz, Inv).ToString();
        Assert.Equal("Next: Standup · Mon 01:00", text);
    }

    [Fact]
    public void Exactly_24h_switches_to_absolute()
    {
        var e = Ev("Tomorrow", TimeSpan.FromHours(24), TimeSpan.FromHours(25));
        Assert.Equal("Next: Tomorrow · Sat 10:00", Fmt(new NextSelection(e)));
    }

    [Fact]
    public void Nothing_upcoming() =>
        Assert.Equal("No upcoming events", Fmt(NoSelection.Instance));

    [Theory]
    [InlineData(null, "(No title)")]
    [InlineData("   ", "(No title)")]
    [InlineData("  Lab\nmeeting\t 2 ", "Lab meeting 2")]
    public void Title_cleanup(string? input, string expected) =>
        Assert.Equal(expected, DisplayFormatter.CleanTitle(input));

    [Fact]
    public void Parts_are_split_for_ellipsizing()
    {
        var e = Ev("A very long title", TimeSpan.Zero, TimeSpan.FromMinutes(5));
        var d = DisplayFormatter.Format(new CurrentSelection(e, []), Now, TimeZoneInfo.Utc, Inv);
        Assert.Equal("Now:", d.Label);
        Assert.Equal("A very long title", d.Title);
        Assert.Equal("5m left", d.Detail);
    }
}
