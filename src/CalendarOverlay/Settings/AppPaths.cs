namespace CalendarOverlay.Settings;

/// <summary>All per-user runtime files live in %LOCALAPPDATA%\CalendarOverlay. Nothing here is in the repo.</summary>
internal static class AppPaths
{
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CalendarOverlay");

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string CacheFile => Path.Combine(DataDir, "cache.json");
    public static string CredentialsFile => Path.Combine(DataDir, "credentials.json");
    public static string TokenDir => Path.Combine(DataDir, "token");
    public static string LogFile => Path.Combine(DataDir, "overlay.log");

    public static void EnsureDataDir() => Directory.CreateDirectory(DataDir);
}
