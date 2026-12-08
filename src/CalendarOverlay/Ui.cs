using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using CalendarOverlay.Core;
using CalendarOverlay.Settings;

namespace CalendarOverlay;

/// <summary>Small WPF helpers shared by the windows: colors and brushes, opening links and files.</summary>
internal static class Ui
{
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>Parses "#rrggbb" (or any WPF color string); false for null, blank or unrecognized text.</summary>
    public static bool TryParseColor(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try { color = (Color)ColorConverter.ConvertFromString(hex.Trim()); return true; }
        catch (FormatException) { return false; }
    }

    public static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>A frozen brush for <paramref name="hex"/>, or null if it isn't a color.</summary>
    public static SolidColorBrush? BrushFromHex(string? hex) => TryParseColor(hex, out var c) ? Frozen(c) : null;

    /// <summary>Opens an http(s) URL in the default browser. Other schemes are refused.</summary>
    public static void OpenUrl(string url)
    {
        if (!Links.IsWeb(url, out var uri))
        {
            Log.Write($"Refusing to open non-http URL: {url}");
            return;
        }
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"Failed to open URL: {ex.Message}"); }
    }

    /// <summary>Opens a local file or folder with its default app (the log, the data folder).</summary>
    public static void OpenPath(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"Couldn't open {Path.GetFileName(path)}: {ex.Message}"); }
    }

    /// <summary>Restores a minimized window and activates it.</summary>
    public static void BringForward(Window window)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }
}

/// <summary>
/// At most one instance of a window (Settings, the setup guide): showing it again brings the open one forward.
/// </summary>
internal sealed class SingleWindow<T> where T : Window
{
    public T? Current { get; private set; }

    public void Show(Func<T> create)
    {
        if (Current is { } open)
        {
            Ui.BringForward(open);
            return;
        }
        var window = create();
        window.Closed += (_, _) => { if (ReferenceEquals(Current, window)) Current = null; };
        Current = window;
        window.Show();
        window.Activate();
    }

    public void Close() => Current?.Close();
}

/// <summary>
/// Windows 11 flyout colors, shared by the right-click menu and the agenda flyout so they always match.
/// </summary>
internal sealed record FlyoutPalette(Color Foreground, Color Background, Color Border, Color Hover, Color Pressed,
    Color DisabledForeground, Color Focus, Color ScrollThumb)
{
    public static readonly FlyoutPalette Light = new(
        Foreground: Color.FromRgb(0x1A, 0x1A, 0x1A),
        Background: Color.FromRgb(0xF9, 0xF9, 0xF9),
        Border: Color.FromArgb(0x1F, 0, 0, 0),
        Hover: Color.FromArgb(0x0A, 0, 0, 0),
        Pressed: Color.FromArgb(0x06, 0, 0, 0),
        DisabledForeground: Color.FromArgb(0x5C, 0, 0, 0),
        Focus: Color.FromArgb(0xE4, 0, 0, 0),
        ScrollThumb: Color.FromArgb(0x72, 0, 0, 0));

    public static readonly FlyoutPalette Dark = new(
        Foreground: Colors.White,
        Background: Color.FromRgb(0x2C, 0x2C, 0x2C),
        Border: Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF),
        Hover: Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF),
        Pressed: Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF),
        DisabledForeground: Color.FromArgb(0x5D, 0xFF, 0xFF, 0xFF),
        Focus: Colors.White,
        ScrollThumb: Color.FromArgb(0x8B, 0xFF, 0xFF, 0xFF));

    public static FlyoutPalette For(bool light) => light ? Light : Dark;
}
