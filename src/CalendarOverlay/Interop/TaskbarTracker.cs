using static CalendarOverlay.Interop.NativeMethods;

namespace CalendarOverlay.Interop;

/// <summary>Where the overlay should go (physical pixels) and whether it should be visible.</summary>
internal readonly record struct TaskbarPlacement(
    bool Visible,
    string Reason,
    RECT Taskbar,
    int AnchorRight,
    bool AnchoredToTray);

/// <summary>
/// Locates the primary taskbar (Shell_TrayWnd) and its notification area (TrayNotifyWnd),
/// and decides whether the overlay should be hidden (auto-hidden taskbar, fullscreen app).
/// Handles are cached and re-validated every call, so an Explorer restart recovers on its own.
/// </summary>
internal sealed class TaskbarTracker
{
    /// <summary>Used only if TrayNotifyWnd can't be found or reports a nonsensical rect.</summary>
    public const double FallbackRightOffsetDip = 260;

    private IntPtr _taskbar;
    private IntPtr _tray;

    public void Invalidate()
    {
        _taskbar = IntPtr.Zero;
        _tray = IntPtr.Zero;
    }

    /// <param name="hideForFullscreen">Off when the user wants the overlay to stay over fullscreen apps (a setting).</param>
    public TaskbarPlacement Compute(IntPtr overlayHwnd, double scale, double gapDip, bool hideForFullscreen = true)
    {
        if (_taskbar == IntPtr.Zero || !IsWindow(_taskbar))
        {
            _taskbar = FindWindow("Shell_TrayWnd", null);
            _tray = IntPtr.Zero;
        }
        if (_taskbar == IntPtr.Zero || !IsWindowVisible(_taskbar) || !GetWindowRect(_taskbar, out var taskbar) || taskbar.IsEmpty)
            return new TaskbarPlacement(false, "taskbar not found", default, 0, false);

        if (_tray == IntPtr.Zero || !IsWindow(_tray))
            _tray = FindWindowEx(_taskbar, IntPtr.Zero, "TrayNotifyWnd", null);

        var monitor = MonitorFromWindow(_taskbar, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref mi);

        // The overlay only supports a horizontal taskbar.
        if (taskbar.Width < taskbar.Height)
            return new TaskbarPlacement(false, "vertical taskbar", taskbar, 0, false);

        var gapPx = (int)Math.Round(gapDip * scale);
        int anchorRight;
        bool anchoredToTray;
        if (_tray != IntPtr.Zero && GetWindowRect(_tray, out var tray) && IsPlausibleTray(tray, taskbar))
        {
            anchorRight = tray.Left - gapPx;
            anchoredToTray = true;
        }
        else
        {
            anchorRight = taskbar.Right - (int)Math.Round(FallbackRightOffsetDip * scale) - gapPx;
            anchoredToTray = false;
        }

        var autoHide = IsAutoHideEnabled();
        if (autoHide && IsSlidOut(taskbar, mi.rcMonitor))
            return new TaskbarPlacement(false, "taskbar auto-hidden", taskbar, anchorRight, anchoredToTray);

        // With auto-hide on, maximized windows cover the whole monitor too, so the window-rect test
        // would hide the overlay while the taskbar is showing. The taskbar's own state decides instead.
        if (hideForFullscreen && IsFullscreenAppActive(overlayHwnd, monitor, checkWindowRect: !autoHide, out var fullscreenDetail))
            return new TaskbarPlacement(false, $"fullscreen app ({fullscreenDetail})", taskbar, anchorRight, anchoredToTray);

        return new TaskbarPlacement(true, "ok", taskbar, anchorRight, anchoredToTray);
    }

    private static bool IsPlausibleTray(RECT tray, RECT taskbar) =>
        !tray.IsEmpty
        && tray.Left > taskbar.Left
        && tray.Right <= taskbar.Right + 1
        && tray.Width < taskbar.Width / 2
        && tray.Top >= taskbar.Top - 1
        && tray.Bottom <= taskbar.Bottom + 1;

    private static bool IsAutoHideEnabled()
    {
        var abd = new APPBARDATA { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>() };
        var state = (uint)SHAppBarMessage(ABM_GETSTATE, ref abd);
        return (state & ABS_AUTOHIDE) != 0;
    }

    private static bool IsSlidOut(RECT taskbar, RECT monitor)
    {
        // When auto-hide is on, the taskbar window slides mostly off-screen while hidden.
        var visibleTop = Math.Max(taskbar.Top, monitor.Top);
        var visibleBottom = Math.Min(taskbar.Bottom, monitor.Bottom);
        var visibleHeight = Math.Max(0, visibleBottom - visibleTop);
        return visibleHeight < taskbar.Height * 0.75;
    }

    private static bool IsFullscreenAppActive(IntPtr overlayHwnd, IntPtr taskbarMonitor, bool checkWindowRect, out string detail)
    {
        detail = "";
        if (SHQueryUserNotificationState(out var quns) == 0 &&
            quns is QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                 or QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
        {
            detail = quns.ToString();
            return true;
        }
        if (!checkWindowRect) return false;

        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == overlayHwnd || fg == GetShellWindow())
            return false;

        var cls = GetClassName(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return false;

        // Start, Search, Alt-Tab and Task View cover the screen but leave the taskbar showing.
        // Only CoreWindow needs the owning process: real UWP apps use that class too.
        if (IsShellOverlay(cls, cls == "Windows.UI.Core.CoreWindow" ? GetProcessName(fg) : null))
            return false;

        if (MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST) != taskbarMonitor)
            return false;

        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(taskbarMonitor, ref mi) || !GetWindowRect(fg, out var r))
            return false;

        // Covers the whole monitor (borderless fullscreen video, F11 browser, games).
        detail = cls;
        return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top
            && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
    }

    /// <summary>
    /// True for shell surfaces that look fullscreen but keep the taskbar visible:
    /// Alt-Tab and Task View (XamlExplorerHostIslandWindow on Windows 11, older classes on
    /// earlier builds), and the Start and Search panes (a CoreWindow owned by their host process).
    /// </summary>
    internal static bool IsShellOverlay(string className, string? processName) => className switch
    {
        "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "TaskSwitcherWnd" or "ForegroundStaging" => true,
        "Windows.UI.Core.CoreWindow" => processName is not null && (
            processName.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase)
            || processName.Equals("SearchHost", StringComparison.OrdinalIgnoreCase)
            || processName.Equals("SearchApp", StringComparison.OrdinalIgnoreCase)),
        _ => false,
    };

    private static string? GetProcessName(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return null;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch (ArgumentException) { return null; }      // exited
        catch (InvalidOperationException) { return null; }
    }
}
