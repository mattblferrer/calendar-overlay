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
            return JsonSerializer.Deserialize<EventCacheData>(File.ReadAllText(AppPaths.CacheFile));
        }
        catch (Exception ex)
        {
            Log.Write($"Cache unreadable, ignoring: {ex.Message}");
            return null;
        }
    }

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
