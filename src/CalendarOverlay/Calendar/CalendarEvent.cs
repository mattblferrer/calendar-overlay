namespace CalendarOverlay.Calendar;

/// <summary>A timed (non all-day) calendar event, already filtered for display.</summary>
/// <param name="Color">
/// Display color as "#rrggbb": the event's own color if it has one, otherwise its calendar's.
/// Null if unknown (e.g. an older cache).
/// </param>
/// <param name="MeetingLink">Video call link (Meet, or a conferencing add-on's), if the event has one.</param>
/// <param name="NeedsResponse">An invitation the user hasn't answered on any copy of it.</param>
/// <param name="Location">Where it is, as typed in Google Calendar (a room, an address, sometimes a link).</param>
/// <param name="ShownAsFree">"Show as: Free" in Google Calendar (the API's transparency "transparent").</param>
/// <param name="EventType">Google's event type: "default", "focusTime", "outOfOffice", …; null in older caches.</param>
public sealed record CalendarEvent(
    string Id,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    string CalendarName,
    string? HtmlLink,
    string? Color = null,
    string? MeetingLink = null,
    bool NeedsResponse = false,
    string? Location = null,
    bool ShownAsFree = false,
    string? EventType = null);
