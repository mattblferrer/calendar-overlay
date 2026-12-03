namespace CalendarOverlay.Settings;

/// <summary>Tiny append-only log for diagnosing a windowless app. Trimmed when it grows past 1 MB.</summary>
internal static class Log
{
    private static readonly Lock Gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                AppPaths.EnsureDataDir();
                var info = new FileInfo(AppPaths.LogFile);
                if (info.Exists && info.Length > 1_000_000) info.Delete();
                File.AppendAllText(AppPaths.LogFile, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
