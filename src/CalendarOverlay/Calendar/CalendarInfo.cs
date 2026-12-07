namespace CalendarOverlay.Calendar;

/// <summary>One of the user's calendars, as the Settings window lists it.</summary>
/// <param name="VisibleInGoogle">Checked (and not hidden) in Google Calendar's sidebar.</param>
public sealed record CalendarInfo(string Id, string Name, string? Color, bool VisibleInGoogle, bool Primary);

/// <summary>One fetch: the events plus what the Settings window shows (calendars, signed-in account).</summary>
internal sealed record FetchResult(List<CalendarEvent> Events, List<CalendarInfo> Calendars, string? AccountEmail);
