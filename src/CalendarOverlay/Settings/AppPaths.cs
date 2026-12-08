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

    /// <summary>Writes to a temporary file first, so a crash mid-write never leaves a half-written file behind.</summary>
    public static void WriteAtomically(string path, string contents)
    {
        EnsureDataDir();
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, contents);
        File.Move(tmp, path, overwrite: true);
    }
}
