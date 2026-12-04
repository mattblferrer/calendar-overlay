using System.Text.Json;

namespace CalendarOverlay.Settings;

internal sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>How often to fetch from Google, in minutes.</summary>
    public int RefreshMinutes { get; set; } = 5;

    /// <summary>Calendar IDs to skip, even if visible in Google Calendar.</summary>
    public List<string> ExcludedCalendarIds { get; set; } = [];

    /// <summary>Include calendars that are hidden (unchecked) in Google Calendar's sidebar.</summary>
    public bool IncludeHiddenCalendars { get; set; }

    /// <summary>Extra distance from the tray, in DIPs. Positive moves the overlay left. Set by Shift+drag.</summary>
    public double OffsetDip { get; set; }

    /// <summary>The event title is ellipsized beyond this width, in DIPs.</summary>
    public double MaxTitleWidthDip { get; set; } = 220;

    /// <summary>Show "+N" when other events overlap the current one.</summary>
    public bool ShowOverlapCount { get; set; } = true;

    /// <summary>Show the event's time range ("7:30 PM to 8:00 PM") as a second row. Toggled from the right-click menu.</summary>
    public bool ShowEventTime { get; set; }

    /// <summary>Set once autostart has been enabled by default, so turning it off sticks.</summary>
    public bool AutoStartInitialized { get; set; }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return Parse(File.ReadAllText(AppPaths.SettingsFile));
        }
        catch (Exception ex)
        {
            Log.Write($"Settings unreadable, using defaults: {ex.Message}");
        }
        return new AppSettings();
    }

    /// <summary>A null list (e.g. <c>"ExcludedCalendarIds": null</c> typed by hand) reads as empty.</summary>
    internal static AppSettings Parse(string json)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new();
        settings.ExcludedCalendarIds ??= [];
        return settings;
    }

    public void Save()
    {
        try
        {
            AppPaths.EnsureDataDir();
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(tmp, AppPaths.SettingsFile, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"Failed to save settings: {ex.Message}");
        }
    }
}
