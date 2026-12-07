using System.Diagnostics;
using System.Windows;
using CalendarOverlay.Settings;

namespace CalendarOverlay.Startup;

/// <summary>
/// A downloaded CalendarOverlay.exe installs itself: it offers to copy itself to
/// %LOCALAPPDATA%\Programs\CalendarOverlay (no admin rights needed), the folder Start with Windows points at, and
/// to replace an older copy there. Builds under a bin\ folder (dotnet run, Visual Studio) never offer.
/// </summary>
internal static class Installer
{
    public static readonly string InstallDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "CalendarOverlay");

    public static string InstalledExe => Path.Combine(InstallDir, "CalendarOverlay.exe");

    /// <summary>Signalled to ask a running copy to exit, so a new version can replace it.</summary>
    public const string ExitEventName = @"Local\CalendarOverlay.Exit";

    private static string? ExePath => Environment.ProcessPath;

    public static bool IsInstalledCopy =>
        ExePath is { } p && IsSameDir(Path.GetDirectoryName(p), InstallDir);

    /// <summary>A build output (bin\Debug, bin\Release, a publish folder under bin): never offers to install.</summary>
    internal static bool IsBuildOutput(string exePath) =>
        exePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part.Equals("bin", StringComparison.OrdinalIgnoreCase));

    private static bool IsSameDir(string? a, string b) =>
        a is not null && Path.GetFullPath(a).TrimEnd('\\').Equals(Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Called first thing at startup. Returns true if this process should exit because the installed copy was
    /// started instead.
    /// </summary>
    public static bool OfferInstall()
    {
        if (ExePath is not { } exe || IsInstalledCopy || IsBuildOutput(exe)) return false;

        var thisVersion = FileVersion(exe);
        var installedVersion = File.Exists(InstalledExe) ? FileVersion(InstalledExe) : null;
        var message = installedVersion is null
            ? "Install Calendar Overlay?\n\n"
              + "It's copied to your user folder (no administrator rights needed) and starts with Windows once you've signed in.\n\n"
              + "Choose No to run it from here without installing."
            : $"Calendar Overlay {Show(installedVersion)} is installed. Replace it with {Show(thisVersion)}?\n\n"
              + "Your settings and sign-in are kept. A running copy is closed first.\n\n"
              + "Choose No to run this copy without installing.";
        var answer = MessageBox.Show(message, "Calendar Overlay", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (answer != MessageBoxResult.Yes) return false;

        try
        {
            CloseRunningCopies();
            Directory.CreateDirectory(InstallDir);
            CopyWithRetry(exe, InstalledExe);
            Log.Write($"Installed {Show(thisVersion)} to {InstallDir}");
            Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = InstallDir });
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"Install failed: {ex}");
            MessageBox.Show($"Couldn't install: {ex.Message}\n\nIt will run from here instead.", "Calendar Overlay",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    /// <summary>Asks other running copies to exit (they listen on <see cref="ExitEventName"/>) and waits for them.</summary>
    private static void CloseRunningCopies()
    {
        var others = Process.GetProcessesByName("CalendarOverlay").Where(p => p.Id != Environment.ProcessId).ToList();
        if (others.Count == 0) return;

        if (EventWaitHandle.TryOpenExisting(ExitEventName, out var exit))
            using (exit) exit.Set();
        foreach (var p in others)
        {
            using (p)
            {
                if (!p.WaitForExit(TimeSpan.FromSeconds(10)))
                    throw new IOException("The running copy of Calendar Overlay didn't close. Exit it from its right-click menu and try again.");
            }
        }
    }

    private static void CopyWithRetry(string from, string to)
    {
        // The old exe can stay locked for a moment after its process ends.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Copy(from, to, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(300);
            }
        }
    }

    private static Version? FileVersion(string path)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path);
            return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart);
        }
        catch { return null; }
    }

    private static string Show(Version? v) => v is null ? "(unknown version)" : v.ToString(3);
}
