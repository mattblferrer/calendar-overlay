using CalendarOverlay.Calendar;
using CalendarOverlay.Core;

namespace CalendarOverlay.Tests;

public class EventColorTests
{
    // Classic values as the API reports them.
    private const string ClassicTomatoEvent = "#dc2127";
    private const string ClassicBlueberryCalendar = "#4986e7";
    private const string Custom = "#123456";

    private static readonly Dictionary<string, string> Palette = new()
    {
        ["9"] = "#5484ed",
        ["11"] = ClassicTomatoEvent,
    };

    [Fact]
    public void Event_color_wins_over_calendar_color() =>
        Assert.Equal("#d50000", GoogleCalendarSource.ResolveColor("11", Palette, ClassicBlueberryCalendar));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("42")] // not in the palette
    public void Otherwise_calendar_color_is_used(string? colorId) =>
        Assert.Equal("#3f51b5", GoogleCalendarSource.ResolveColor(colorId, Palette, ClassicBlueberryCalendar));

    [Fact]
    public void Missing_palette_uses_calendar_color() =>
        Assert.Equal("#3f51b5", GoogleCalendarSource.ResolveColor("11", null, ClassicBlueberryCalendar));

    [Fact]
    public void No_colors_at_all_is_null() =>
        Assert.Null(GoogleCalendarSource.ResolveColor(null, null, null));

    [Theory]
    [InlineData("#f83a22", "#d50000")] // calendar Tomato
    [InlineData("#c2c2c2", "#616161")] // calendar Graphite
    [InlineData("#9FE1E7", "#039be5")] // calendar Peacock, upper case
    [InlineData("#46d6db", "#039be5")] // event Peacock
    [InlineData("#e1e1e1", "#616161")] // event Graphite
    public void Classic_colors_map_to_website_shades(string classic, string modern) =>
        Assert.Equal(modern, GoogleColors.ToWebsiteShade(classic));

    [Fact]
    public void Custom_colors_pass_through() =>
        Assert.Equal(Custom, GoogleColors.ToWebsiteShade(Custom));

    [Fact]
    public void Null_stays_null() =>
        Assert.Null(GoogleColors.ToWebsiteShade(null));
}
