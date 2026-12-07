using System.Globalization;
using CalendarOverlay.Calendar;

namespace CalendarOverlay.Core;

/// <summary>One row of the agenda flyout, already formatted for display.</summary>
/// <param name="When">Time range, e.g. "5:15 PM – 5:45 PM" or "Tomorrow, 9:00 AM – 9:30 AM".</param>
/// <param name="Relative">Short countdown on the right, e.g. "Now", "in 25m"; empty for events past 24 hours.</param>
/// <param name="Link">What clicking the row opens: the meeting link or the event in Google Calendar (see <see cref="OpensMeeting"/>).</param>
/// <param name="Dimmed">An unanswered invitation, and those are set to be dimmed.</param>
/// <param name="Location">Where it is, on one line; null when the event has none.</param>
public sealed record AgendaRow(
    string Title,
    string When,
    string Relative,
    string CalendarName,
    string? Color,
    string? Link,
    bool IsNow,
    bool Dimmed = false,
    bool OpensMeeting = false,
    string? Location = null);

public static class Agenda
{
    public const int DefaultUpcomingCount = 5;
    public const int MinUpcomingCount = 1;
    public const int MaxUpcomingCount = 10;

    /// <summary>Keeps a stored count (settings.json can be edited by hand) inside the range the Settings window offers.</summary>
    public static int ClampUpcomingCount(int count) => Math.Clamp(count, MinUpcomingCount, MaxUpcomingCount);

    /// <summary>
    /// Events in progress (soonest to end first), followed by the next <paramref name="upcomingCount"/>
    /// events that haven't started yet. Same interval rules as <see cref="EventSelector"/>:
    /// start-inclusive, end-exclusive. Unanswered invitations are hidden or dimmed as set, and the
    /// <paramref name="filter"/>'s events are left out, as on the overlay.
    /// </summary>
    public static IReadOnlyList<AgendaRow> Build(
        IEnumerable<CalendarEvent> events,
        DateTimeOffset now,
        TimeZoneInfo timeZone,
        CultureInfo culture,
        int upcomingCount = DefaultUpcomingCount,
        EventClickAction clickAction = EventClickAction.OpenInCalendar,
        UnansweredEvents unanswered = UnansweredEvents.Show,
        EventFilter? filter = null)
    {
        var list = OverlayView.Visible(events, unanswered, filter);

        var current = list
            .Where(e => e.Start <= now && now < e.End)
            .OrderBy(e => e.End).ThenBy(e => e.Start);

        var upcoming = list
            .Where(e => e.Start > now)
            .OrderBy(e => e.Start).ThenBy(e => e.End)
            .Take(Math.Max(0, upcomingCount));

        return current.Select(e => Row(e, isNow: true))
            .Concat(upcoming.Select(e => Row(e, isNow: false)))
            .ToList();

        AgendaRow Row(CalendarEvent e, bool isNow)
        {
            var join = clickAction == EventClickAction.JoinMeeting && !string.IsNullOrEmpty(e.MeetingLink);
            return new(
                DisplayFormatter.CleanTitle(e.Title),
                FormatWhen(e, now, timeZone, culture),
                isNow ? "Now"
                    : e.Start - now < DisplayFormatter.RelativeLimit ? $"in {DisplayFormatter.FormatDuration(e.Start - now)}"
                    : "",
                e.CalendarName,
                e.Color,
                join ? e.MeetingLink : e.HtmlLink,
                isNow,
                Dimmed: unanswered == UnansweredEvents.Dim && e.NeedsResponse,
                OpensMeeting: join,
                Location: OneLine(e.Location));
        }
    }

    /// <summary>A location typed over several lines (an address), joined with commas; null if blank.</summary>
    public static string? OneLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>"5:15 PM – 5:45 PM", prefixed with "Tomorrow, " or "Sat, " when not today.</summary>
    public static string FormatWhen(CalendarEvent e, DateTimeOffset now, TimeZoneInfo timeZone, CultureInfo culture)
    {
        var start = TimeZoneInfo.ConvertTime(e.Start, timeZone);
        var end = TimeZoneInfo.ConvertTime(e.End, timeZone);
        var today = TimeZoneInfo.ConvertTime(now, timeZone).Date;

        var day = start.Date == today ? ""
            : start.Date == today.AddDays(1) ? "Tomorrow, "
            : start.ToString("ddd", culture) + ", ";
        var endText = end.Date == start.Date
            ? end.ToString("t", culture)
            : end.ToString("ddd ", culture) + end.ToString("t", culture);
        return $"{day}{start.ToString("t", culture)} – {endText}";
    }
}
