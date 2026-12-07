using System.Text.Json;
using System.Text.Json.Serialization;
using CalendarOverlay.Core;

namespace CalendarOverlay.Settings;

/// <summary>What a settings change affects, so listeners only redo what they need.</summary>
[Flags]
internal enum SettingsChange
{
    None = 0,
    /// <summary>Overlay text, tooltip or flyout content.</summary>
    Display = 1,
    /// <summary>Overlay size or position (title width, offset, text size, fullscreen hiding).</summary>
    Placement = 2,
    /// <summary>Light/dark colors.</summary>
    Theme = 4,
    /// <summary>Which calendars are fetched, or how often: needs a refetch.</summary>
    Fetch = 8,
    /// <summary>Anything else (e.g. autostart).</summary>
    General = 16,
}

internal sealed class AppSettings
{
    public const int MinRefreshMinutes = 1, MaxRefreshMinutes = 60;
    public const double TitleWidthMinDip = 80, TitleWidthMaxDip = 600;
    public const double MinFontSize = 10, MaxFontSize = 16, DefaultFontSize = 12;
    public const int MaxHeadsUpMinutes = 60;
    public const int MaxJoinMinutes = 60;
    public const double MaxOffsetDip = 3000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new LenientEnumConverter() }, // "LookAhead": "Today", not 2, in a hand-editable file
    };

    /// <summary>How often to fetch from Google, in minutes.</summary>
    public int RefreshMinutes { get; set; } = 5;

    /// <summary>Calendar IDs to skip, even if visible in Google Calendar. Unchecked in the Settings window.</summary>
    public List<string> ExcludedCalendarIds { get; set; } = [];

    /// <summary>Include calendars that are hidden (unchecked) in Google Calendar's sidebar.</summary>
    public bool IncludeHiddenCalendars { get; set; }

    /// <summary>Extra distance from the tray, in DIPs. Positive moves the overlay left. Set by Shift+drag or Settings.</summary>
    public double OffsetDip { get; set; }

    /// <summary>The event title is ellipsized beyond this width, in DIPs.</summary>
    public double MaxTitleWidthDip { get; set; } = 220;

    /// <summary>Overlay text size, in DIPs.</summary>
    public double FontSize { get; set; } = DefaultFontSize;

    /// <summary>Light or dark colors for the overlay, its menu and the flyout; System follows the taskbar.</summary>
    public OverlayTheme Theme { get; set; } = OverlayTheme.System;

    /// <summary>Show "+N" when other events overlap the current one.</summary>
    public bool ShowOverlapCount { get; set; } = true;

    /// <summary>Show the event's time range ("7:30 PM to 8:00 PM") as a second row. Also in the right-click menu.</summary>
    public bool ShowEventTime { get; set; }

    /// <summary>"25m left" / "in 1h 10m", or "until 2:30 PM" / "at 3:00 PM".</summary>
    public TimeStyle TimeStyle { get; set; } = TimeStyle.Countdown;

    /// <summary>When nothing is in progress, show "Free for 1h 10m" instead of the next event.</summary>
    public bool ShowFreeTime { get; set; }

    /// <summary>Tint the overlay this many minutes before the next event starts. 0 is off.</summary>
    public int HeadsUpMinutes { get; set; }

    /// <summary>How far ahead the taskbar looks for the next event.</summary>
    public LookAhead LookAhead { get; set; } = LookAhead.Any;

    /// <summary>Invitations the user hasn't answered: show, dim or hide them.</summary>
    public UnansweredEvents UnansweredEvents { get; set; } = UnansweredEvents.Show;

    /// <summary>What clicking an event in the flyout opens.</summary>
    public EventClickAction EventClickAction { get; set; } = EventClickAction.OpenInCalendar;

    /// <summary>
    /// Show a Join button on the overlay for a meeting with a video link while it's on, and this many minutes
    /// before it starts. 0 is off.
    /// </summary>
    public int JoinButtonMinutes { get; set; } = 10;

    /// <summary>Leave out events set to "Show as: Free" in Google Calendar.</summary>
    public bool HideShownAsFree { get; set; }

    /// <summary>Leave out Google Calendar's Focus time blocks.</summary>
    public bool HideFocusTime { get; set; }

    /// <summary>Leave out Google Calendar's Out of office blocks.</summary>
    public bool HideOutOfOffice { get; set; }

    /// <summary>Leave out events whose title contains any of these (any case).</summary>
    public List<string> HiddenKeywords { get; set; } = [];

    /// <summary>Hide while a fullscreen app (video, game, presentation) is in front.</summary>
    public bool HideInFullscreen { get; set; } = true;

    /// <summary>How many upcoming events the click flyout lists, besides the ones in progress.</summary>
    public int UpcomingEventCount { get; set; } = Agenda.DefaultUpcomingCount;

    /// <summary>Check GitHub once a day for a newer release (Settings → About).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Set once autostart has been enabled by default, so turning it off sticks.</summary>
    public bool AutoStartInitialized { get; set; }

    /// <summary>Raised (on the UI thread) after a change is saved. See <see cref="SaveAndNotify"/>.</summary>
    public event Action<SettingsChange>? Changed;

    [JsonIgnore]
    public DisplayOptions DisplayOptions => new(
        ShowOverlapCount, ShowEventTime, TimeStyle, ShowFreeTime, HeadsUpMinutes, LookAhead, UnansweredEvents,
        JoinButtonMinutes, EventFilter);

    [JsonIgnore]
    public EventFilter EventFilter => new(HideShownAsFree, HideFocusTime, HideOutOfOffice, HiddenKeywords);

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

    /// <summary>
    /// A null list (e.g. <c>"ExcludedCalendarIds": null</c> typed by hand) reads as empty, keywords are tidied
    /// like the Settings window does, numbers outside what the
    /// Settings window offers are pulled into range, and unknown enum numbers fall back to the default.
    /// </summary>
    internal static AppSettings Parse(string json)
    {
        var s = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new();
        s.ExcludedCalendarIds ??= [];
        s.HiddenKeywords = EventFilter.ParseKeywords(string.Join(",", (s.HiddenKeywords ?? []).Where(k => k is not null)));
        s.UpcomingEventCount = Agenda.ClampUpcomingCount(s.UpcomingEventCount);
        s.RefreshMinutes = Math.Clamp(s.RefreshMinutes, MinRefreshMinutes, MaxRefreshMinutes);
        s.MaxTitleWidthDip = ClampFinite(s.MaxTitleWidthDip, TitleWidthMinDip, TitleWidthMaxDip, 220);
        s.FontSize = ClampFinite(s.FontSize, MinFontSize, MaxFontSize, DefaultFontSize);
        s.OffsetDip = ClampFinite(s.OffsetDip, -OverlayWindow.TrayGapDip, MaxOffsetDip, 0);
        s.HeadsUpMinutes = Math.Clamp(s.HeadsUpMinutes, 0, MaxHeadsUpMinutes);
        s.JoinButtonMinutes = Math.Clamp(s.JoinButtonMinutes, 0, MaxJoinMinutes);
        s.Theme = Defined(s.Theme);
        s.TimeStyle = Defined(s.TimeStyle);
        s.LookAhead = Defined(s.LookAhead);
        s.UnansweredEvents = Defined(s.UnansweredEvents);
        s.EventClickAction = Defined(s.EventClickAction);
        return s;
    }

    private static double ClampFinite(double v, double min, double max, double fallback) =>
        double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    private static T Defined<T>(T value) where T : struct, Enum => Enum.IsDefined(value) ? value : default;

    /// <summary>What <see cref="Save"/> writes to settings.json.</summary>
    internal string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public void Save()
    {
        try
        {
            AppPaths.EnsureDataDir();
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, ToJson());
            File.Move(tmp, AppPaths.SettingsFile, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"Failed to save settings: {ex.Message}");
        }
    }

    /// <summary>
    /// Enums as names. An unknown name (a typo in a hand-edited file) reads as that setting's default rather than
    /// failing the whole file, which would reset every other setting too.
    /// </summary>
    private sealed class LenientEnumConverter : JsonConverterFactory
    {
        public override bool CanConvert(Type t) => t.IsEnum;

        public override JsonConverter CreateConverter(Type t, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(t))!;

        private sealed class Converter<T> : JsonConverter<T> where T : struct, Enum
        {
            public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                var value = reader.TokenType switch
                {
                    JsonTokenType.String when Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var v) && Enum.IsDefined(v) => v,
                    JsonTokenType.Number when reader.TryGetInt32(out var n) && Enum.IsDefined(typeof(T), n) => (T)Enum.ToObject(typeof(T), n),
                    _ => default,
                };
                // An object or array has to be read to its end, or the serializer rejects the whole file.
                reader.Skip();
                return value;
            }

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
                writer.WriteStringValue(value.ToString());
        }
    }

    /// <summary>Saves, then tells the overlay, the controller and the Settings window what changed.</summary>
    public void SaveAndNotify(SettingsChange what)
    {
        Save();
        Changed?.Invoke(what);
    }
}
