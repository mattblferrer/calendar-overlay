namespace CalendarOverlay.Calendar;

/// <summary>A timed (non all-day) calendar event, already filtered for display.</summary>
public sealed record CalendarEvent(
    string Id,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    string CalendarName,
    string? HtmlLink);
