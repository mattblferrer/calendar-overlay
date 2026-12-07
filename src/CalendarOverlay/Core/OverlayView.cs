using System.Globalization;
using CalendarOverlay.Calendar;

namespace CalendarOverlay.Core;

/// <summary>What the overlay shows, with every display setting applied.</summary>
/// <param name="Shown">The event the text is about (its color goes on the strip); null for free time and empty states.</param>
/// <param name="HeadsUp">The next event starts within the heads-up time: the overlay is tinted in its color.</param>
/// <param name="DimTitle">The shown event is an unanswered invitation and those are set to be dimmed.</param>
/// <param name="Selection">Now/Next ignoring <see cref="LookAhead"/>, so the tooltip can still name a later event.</param>
/// <param name="JoinLink">The shown event's video link, when the overlay should offer a Join button for it.</param>
public sealed record OverlayModel(
    DisplayText Text, CalendarEvent? Shown, bool HeadsUp, bool DimTitle, Selection Selection, string? JoinLink = null);

public static class OverlayView
{
    public const string NothingToday = "No more events today";
    public const string NothingIn24Hours = "Nothing in the next 24 hours";

    /// <summary>
    /// The events the user wants to see at all: minus the <paramref name="filter"/>'s (blocked-off time, keywords)
    /// and, if set to hide, unanswered invitations. The overlay and the flyout both start from this.
    /// </summary>
    public static List<CalendarEvent> Visible(IEnumerable<CalendarEvent> events, UnansweredEvents unanswered, EventFilter? filter = null) =>
        events
            .Where(e => !(unanswered == UnansweredEvents.Hide && e.NeedsResponse))
            .Where(e => filter is null || !filter.Hides(e))
            .ToList();

    /// <summary>
    /// Events starting at or after this are too far ahead to show. Today ends at the next local midnight;
    /// null means no limit.
    /// </summary>
    public static DateTimeOffset? LookAheadLimit(LookAhead lookAhead, DateTimeOffset now, TimeZoneInfo timeZone)
    {
        switch (lookAhead)
        {
            case LookAhead.Next24Hours:
                return now + TimeSpan.FromHours(24);
            case LookAhead.Today:
                var midnight = TimeZoneInfo.ConvertTime(now, timeZone).Date.AddDays(1);
                // Where clocks change at midnight, local midnight may not exist; the day then ends an hour later.
                while (timeZone.IsInvalidTime(midnight)) midnight = midnight.AddHours(1);
                return new DateTimeOffset(midnight, timeZone.GetUtcOffset(midnight));
            default:
                return null;
        }
    }

    public static OverlayModel Build(
        IEnumerable<CalendarEvent> events, DateTimeOffset now, TimeZoneInfo timeZone, CultureInfo culture, DisplayOptions o)
    {
        var selection = EventSelector.Select(Visible(events, o.Unanswered, o.Filter), now);
        bool Dim(CalendarEvent e) => o.Unanswered == UnansweredEvents.Dim && e.NeedsResponse;
        DisplayText Format(Selection s) =>
            DisplayFormatter.Format(s, now, timeZone, culture, o.ShowOverlapCount, o.ShowTime, o.TimeStyle);
        string? Join(CalendarEvent e) => o.JoinMinutes > 0 && !string.IsNullOrEmpty(e.MeetingLink) ? e.MeetingLink : null;

        switch (selection)
        {
            case CurrentSelection c:
                return new(Format(c), c.Event, false, Dim(c.Event), selection, Join(c.Event));

            case NextSelection n:
                if (LookAheadLimit(o.LookAhead, now, timeZone) is { } limit && n.Event.Start >= limit)
                {
                    var empty = o.LookAhead == LookAhead.Today ? NothingToday : NothingIn24Hours;
                    return new(new DisplayText(empty, "", ""), null, false, false, selection);
                }

                var until = n.Event.Start - now;
                var headsUp = o.HeadsUpMinutes > 0 && until <= TimeSpan.FromMinutes(o.HeadsUpMinutes);
                // A meeting you can join soon gets its Join button on the overlay.
                var join = until <= TimeSpan.FromMinutes(o.JoinMinutes) ? Join(n.Event) : null;
                // The heads-up and the Join button win over free time: a few minutes before, say what's coming,
                // not that you're free.
                if (o.ShowFreeTime && !headsUp && join is null)
                    return new(DisplayFormatter.FormatFreeTime(n.Event.Start, now, timeZone, culture, o.TimeStyle),
                        null, false, false, selection);
                return new(Format(n), n.Event, headsUp, Dim(n.Event), selection, join);

            default:
                return new(Format(selection), null, false, false, selection);
        }
    }
}
