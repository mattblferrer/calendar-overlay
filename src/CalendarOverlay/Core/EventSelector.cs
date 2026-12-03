using CalendarOverlay.Calendar;

namespace CalendarOverlay.Core;

public abstract record Selection;

/// <summary>An event is in progress. <paramref name="Overlapping"/> are the other in-progress events.</summary>
public sealed record CurrentSelection(CalendarEvent Event, IReadOnlyList<CalendarEvent> Overlapping) : Selection;

/// <summary>Nothing is in progress; this is the soonest upcoming event.</summary>
public sealed record NextSelection(CalendarEvent Event) : Selection;

/// <summary>Nothing in progress and nothing upcoming in the fetched window.</summary>
public sealed record NoSelection : Selection
{
    public static readonly NoSelection Instance = new();
}

public static class EventSelector
{
    /// <summary>
    /// Picks what to show. Events are start-inclusive and end-exclusive, so at a
    /// back-to-back boundary the new event wins. When several events are in progress,
    /// the one ending soonest is shown and the rest are reported as overlapping.
    /// </summary>
    public static Selection Select(IEnumerable<CalendarEvent> events, DateTimeOffset now)
    {
        var valid = events.Where(e => e.End >= e.Start).ToList();

        var current = valid
            .Where(e => e.Start <= now && now < e.End)
            .OrderBy(e => e.End)
            .ThenBy(e => e.Start)
            .ThenBy(e => e.Title, StringComparer.Ordinal)
            .ThenBy(e => e.Id, StringComparer.Ordinal)
            .ToList();

        if (current.Count > 0)
            return new CurrentSelection(current[0], current.Skip(1).ToList());

        var next = valid
            .Where(e => e.Start > now)
            .OrderBy(e => e.Start)
            .ThenBy(e => e.End)
            .ThenBy(e => e.Title, StringComparer.Ordinal)
            .ThenBy(e => e.Id, StringComparer.Ordinal)
            .FirstOrDefault();

        return next is null ? NoSelection.Instance : new NextSelection(next);
    }
}
