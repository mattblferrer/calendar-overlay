using System.Text.Json;
using CalendarOverlay.Settings;

namespace CalendarOverlay.Calendar;

/// <summary>The last successful fetch, persisted so the overlay has something to show offline or at boot.</summary>
internal sealed record EventCacheData(DateTimeOffset FetchedAt, List<CalendarEvent> Events);

internal static class EventCache
{
    public static EventCacheData? Load()
    {
        try
        {
            if (!File.Exists(AppPaths.CacheFile)) return null;
            return Parse(File.ReadAllText(AppPaths.CacheFile));
        }
        catch (Exception ex)
        {
            Log.Write($"Cache unreadable, ignoring: {ex.Message}");
            return null;
        }
    }

    /// <summary>A missing or null event list (hand-edited file) reads as empty rather than breaking rendering.</summary>
    internal static EventCacheData? Parse(string json) =>
        JsonSerializer.Deserialize<EventCacheData>(json) is { } data
            ? data with { Events = data.Events?.Where(e => e is not null).ToList() ?? [] }
            : null;

    public static void Save(EventCacheData data)
    {
        try
        {
            AppPaths.EnsureDataDir();
            var tmp = AppPaths.CacheFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data));
            File.Move(tmp, AppPaths.CacheFile, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"Failed to write cache: {ex.Message}");
        }
    }

    public static void Delete()
    {
        try { File.Delete(AppPaths.CacheFile); } catch { /* best effort */ }
    }
}
