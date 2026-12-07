using CalendarOverlay.Calendar;

namespace CalendarOverlay.Core;

/// <summary>
/// Events the user doesn't want on the taskbar or in the flyout at all, like blocked-off time. Applied locally
/// (not when fetching), so changing it takes effect at once and the cache keeps everything.
/// </summary>
/// <param name="HideShownAsFree">Events set to "Show as: Free" in Google Calendar.</param>
/// <param name="HideFocusTime">Google Calendar's Focus time blocks.</param>
/// <param name="HideOutOfOffice">Google Calendar's Out of office blocks.</param>
/// <param name="HiddenKeywords">Events whose title contains any of these (any case).</param>
public sealed record EventFilter(
    bool HideShownAsFree = false,
    bool HideFocusTime = false,
    bool HideOutOfOffice = false,
    IReadOnlyList<string>? HiddenKeywords = null)
{
    public static readonly EventFilter None = new();

    public bool Hides(CalendarEvent e) =>
        (HideShownAsFree && e.ShownAsFree)
        || (HideFocusTime && e.EventType == "focusTime")
        || (HideOutOfOffice && e.EventType == "outOfOffice")
        || (HiddenKeywords is { Count: > 0 } words
            && words.Any(w => !string.IsNullOrWhiteSpace(w) && e.Title.Contains(w.Trim(), StringComparison.CurrentCultureIgnoreCase)));

    /// <summary>
    /// The keywords as typed in Settings: separated by commas, trimmed, empty ones and repeats (any case) dropped.
    /// </summary>
    public static List<string> ParseKeywords(string? text) =>
        (text ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
}
