namespace CalendarOverlay.Calendar;

/// <summary>A timed (non all-day) calendar event, already filtered for display.</summary>
/// <param name="Color">
/// Display color as "#rrggbb": the event's own color if it has one, otherwise its calendar's.
/// Null if unknown (e.g. an older cache).
/// </param>
/// <param name="MeetingLink">Video call link (Meet, or a conferencing add-on's), if the event has one.</param>
/// <param name="NeedsResponse">An invitation the user hasn't answered on any copy of it.</param>
public sealed record CalendarEvent(
    string Id,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    string CalendarName,
    string? HtmlLink,
    string? Color = null,
    string? MeetingLink = null,
    bool NeedsResponse = false);
