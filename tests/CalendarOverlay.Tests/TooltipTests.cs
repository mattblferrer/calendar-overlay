using System.Globalization;
using CalendarOverlay.Calendar;
using CalendarOverlay.Core;

namespace CalendarOverlay.Tests;

public class TooltipTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private static CalendarEvent Ev(string title, int startMin, int endMin, string cal = "Personal") =>
        new(title, title, Now.AddMinutes(startMin), Now.AddMinutes(endMin), cal, null);

    private static string Tip(Selection s) =>
        OverlayController.BuildTooltip(s, Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture);

    [Fact]
    public void Current_with_overlaps_lists_them()
    {
        var tip = Tip(new CurrentSelection(Ev("Thesis", -30, 25), [Ev("Office hours", -10, 60, "School")]));
        Assert.Equal("Thesis\n09:30 – 10:25 · Personal\n\nAlso happening now:\n• Office hours (until 11:00)", tip);
    }

    [Fact]
    public void Next_on_another_day_includes_weekday()
    {
        var tip = Tip(new NextSelection(Ev("Standup", 3 * 24 * 60 - 60, 3 * 24 * 60)));
        Assert.Equal("Standup\nMon 09:00 – 10:00 · Personal", tip);
    }

    [Fact]
    public void Nothing_scheduled() =>
        Assert.Equal("Nothing scheduled in the next 7 days.", Tip(NoSelection.Instance));
}
