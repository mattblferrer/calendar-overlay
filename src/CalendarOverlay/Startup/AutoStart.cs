using CalendarOverlay.Settings;
using Microsoft.Win32;

namespace CalendarOverlay.Startup;

/// <summary>Per-user "start with Windows" via HKCU\...\Run. No admin rights needed.</summary>
internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CalendarOverlay";

    private static string ExePath => Environment.ProcessPath ?? throw new InvalidOperationException("No process path");

    /// <summary>The exe the Run entry launches, or null if there's no entry.</summary>
    public static string? RegisteredPath
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string v ? v.Trim().Trim('"') : null;
        }
    }

    public static bool IsEnabled =>
        RegisteredPath?.Equals(ExePath, StringComparison.OrdinalIgnoreCase) == true;

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, $"\"{ExePath}\"");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>
    /// The user's own choice (right-click menu or Settings window). Remembered, so the on-by-default
    /// after sign-in doesn't turn it back on.
    /// </summary>
    public static void SetByUser(bool enabled, AppSettings settings)
    {
        try { Set(enabled); }
        catch (Exception ex) { Log.Write($"AutoStart toggle failed: {ex.Message}"); }
        settings.AutoStartInitialized = true;
        settings.SaveAndNotify(SettingsChange.General);
    }
}
