using CalendarOverlay.Calendar;
using CalendarOverlay.Core;

namespace CalendarOverlay.Tests;

public class EventSelectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private static CalendarEvent Ev(string title, int startMin, int endMin) =>
        new(title, title, Now.AddMinutes(startMin), Now.AddMinutes(endMin), "Cal", null);

    [Fact]
    public void Empty_list_returns_none() =>
        Assert.IsType<NoSelection>(EventSelector.Select([], Now));

    [Fact]
    public void In_progress_event_is_current()
    {
        var sel = Assert.IsType<CurrentSelection>(EventSelector.Select([Ev("A", -10, 20)], Now));
        Assert.Equal("A", sel.Event.Title);
        Assert.Empty(sel.Overlapping);
    }

    [Fact]
    public void Overlapping_picks_soonest_ending_and_counts_others()
    {
        var sel = Assert.IsType<CurrentSelection>(EventSelector.Select(
            [Ev("Long", -60, 60), Ev("Short", -5, 15), Ev("Mid", -30, 30)], Now));
        Assert.Equal("Short", sel.Event.Title);
        Assert.Equal(2, sel.Overlapping.Count);
    }

    [Fact]
    public void Current_beats_upcoming()
    {
        var sel = Assert.IsType<CurrentSelection>(EventSelector.Select([Ev("Soon", 5, 30), Ev("Now", -5, 60)], Now));
        Assert.Equal("Now", sel.Event.Title);
    }

    [Fact]
    public void No_current_returns_earliest_upcoming()
    {
        var sel = Assert.IsType<NextSelection>(EventSelector.Select([Ev("Later", 120, 180), Ev("Sooner", 30, 60)], Now));
        Assert.Equal("Sooner", sel.Event.Title);
    }

    [Fact]
    public void Event_that_just_ended_is_not_current()
    {
        var sel = Assert.IsType<NextSelection>(EventSelector.Select([Ev("Ended", -30, 0), Ev("Next", 10, 20)], Now));
        Assert.Equal("Next", sel.Event.Title);
    }

    [Fact]
    public void Only_past_events_returns_none() =>
        Assert.IsType<NoSelection>(EventSelector.Select([Ev("Past", -60, -30)], Now));

    [Fact]
    public void Back_to_back_boundary_new_event_wins()
    {
        var sel = Assert.IsType<CurrentSelection>(EventSelector.Select([Ev("First", -30, 0), Ev("Second", 0, 30)], Now));
        Assert.Equal("Second", sel.Event.Title);
        Assert.Empty(sel.Overlapping);
    }

    [Fact]
    public void Event_starting_exactly_now_is_current() =>
        Assert.IsType<CurrentSelection>(EventSelector.Select([Ev("A", 0, 30)], Now));

    [Fact]
    public void Zero_length_event_is_never_current_but_can_be_next()
    {
        Assert.IsType<NoSelection>(EventSelector.Select([Ev("Zero", 0, 0)], Now));
        Assert.IsType<NextSelection>(EventSelector.Select([Ev("Zero", 5, 5)], Now));
    }

    [Fact]
    public void Same_start_upcoming_prefers_shorter()
    {
        var sel = Assert.IsType<NextSelection>(EventSelector.Select([Ev("Long", 10, 70), Ev("Short", 10, 20)], Now));
        Assert.Equal("Short", sel.Event.Title);
    }
}
