using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CalendarOverlay.Core;
using CalendarOverlay.Interop;
using CalendarOverlay.Settings;
using CalendarOverlay.Startup;
using Microsoft.Win32;
using static CalendarOverlay.Interop.NativeMethods;

namespace CalendarOverlay;

/// <summary>
/// A borderless, non-activating, topmost window pinned over the taskbar just left of the tray.
/// Knows nothing about calendars: the app pushes text in through <see cref="SetContent"/>.
/// </summary>
public partial class OverlayWindow : Window
{
    /// <summary>Space between the overlay's right edge and the tray, in DIPs.</summary>
    private const double TrayGapDip = 4;

    private readonly AppSettings _settings;
    private readonly TaskbarTracker _tracker = new();
    private readonly DispatcherTimer _placementTimer;
    private readonly uint _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");

    private IntPtr _hwnd;
    private IntPtr _winEventHook;
    private WinEventDelegate? _winEventProc; // kept in a field so the GC doesn't collect it while hooked
    private string _lastPlacementReason = "";
    private bool _lastAnchoredToTray = true;

    private Brush _hoverBrush = Brushes.Transparent;
    private bool _dragging;
    private double _dragStartScreenX;
    private double _dragStartOffset;
    private MenuItem? _autoStartItem;
    private long _menuClosedAt;
    private const long MenuDismissGraceMs = 400;

    public event Action? Clicked;
    public event Action? RefreshRequested;
    public event Action? SignOutRequested;
    public event Action? ExitRequested;

    internal OverlayWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();

        _placementTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _placementTimer.Tick += (_, _) => UpdatePlacement();

        Root.MouseEnter += (_, _) => Hover.Background = _hoverBrush;
        Root.MouseLeave += (_, _) => { if (!_dragging) Hover.Background = Brushes.Transparent; };
        Root.MouseLeftButtonDown += OnMouseLeftButtonDown;
        Root.MouseMove += OnMouseMove;
        Root.MouseLeftButtonUp += OnMouseLeftButtonUp;
        Root.ContextMenu = BuildContextMenu();
        ToolTipService.SetInitialShowDelay(Root, 400);
        ToolTipService.SetShowDuration(Root, 30_000);

        SourceInitialized += OnSourceInitialized;
        DpiChanged += (_, _) => UpdatePlacement();
        Closed += OnClosed;

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        ApplyTheme();
    }

    /// <summary>Creates the HWND and starts tracking the taskbar. Call once instead of Show().</summary>
    public void Start()
    {
        new WindowInteropHelper(this).EnsureHandle();
        _placementTimer.Start();
        UpdatePlacement();
    }

    public void SetContent(DisplayText text, string tooltip, bool stale, string? calendarColor = null)
    {
        SetCalendarStrip(calendarColor);
        LabelText.Text = text.Label;
        TitleText.Text = text.Title;
        TitleText.Visibility = string.IsNullOrEmpty(text.Title) ? Visibility.Collapsed : Visibility.Visible;
        DetailText.Text = string.IsNullOrEmpty(text.Detail) ? "" : DisplayFormatter.Separator + text.Detail;
        ContentPanel.Opacity = stale ? 0.55 : 1.0;

        var fullTooltip = tooltip + Environment.NewLine + Environment.NewLine + "Click for upcoming events · Shift+drag to move";
        if (!Equals(Root.ToolTip, fullTooltip))
            Root.ToolTip = fullTooltip;

        UpdatePlacement();
    }

    private string? _stripColor;

    private void SetCalendarStrip(string? hex)
    {
        if (hex == _stripColor) return;
        _stripColor = hex;

        Color color = default;
        var ok = false;
        if (!string.IsNullOrWhiteSpace(hex))
        {
            try { color = (Color)ColorConverter.ConvertFromString(hex.Trim()); ok = true; }
            catch (FormatException) { Log.Write($"Unrecognized calendar color '{hex}'"); }
        }

        if (ok)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            CalendarStrip.Background = brush;
            CalendarStrip.Visibility = Visibility.Visible;
        }
        else
        {
            CalendarStrip.Visibility = Visibility.Collapsed;
        }
    }

    // ---------------------------------------------------------------- window plumbing

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;

        // Hide from Alt-Tab and never take focus.
        var ex = (long)GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        ex = (ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex));

        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        // Clicking the taskbar (or opening Start) raises it above us; re-assert z-order whenever the foreground changes.
        // Another app taking the foreground also means the user clicked away, so close the menu and flyout,
        // the way taskbar menus close. (Own-process changes are skipped, so opening them doesn't trigger this.)
        _winEventProc = (_, _, _, _, _, _, _) => Dispatcher.BeginInvoke(() =>
        {
            if (Root.ContextMenu is { IsOpen: true } menu) menu.IsOpen = false;
            CloseAgenda();
            UpdatePlacement();
        }, DispatcherPriority.Background);
        _winEventHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _winEventProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(MA_NOACTIVATE);
        }
        if (msg == _taskbarCreatedMsg)
        {
            // Explorer restarted: the old taskbar handles are gone.
            Log.Write("TaskbarCreated received; re-finding taskbar");
            _tracker.Invalidate();
            Dispatcher.BeginInvoke(UpdatePlacement, DispatcherPriority.Background);
        }
        return IntPtr.Zero;
    }

    private void UpdatePlacement()
    {
        if (_hwnd == IntPtr.Zero) return;

        var dpi = GetDpiForWindow(_hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var placement = _tracker.Compute(_hwnd, scale, TrayGapDip + _settings.OffsetDip);

        if (placement.Reason != _lastPlacementReason)
        {
            Log.Write($"Placement: {placement.Reason} (taskbar {placement.Taskbar}, anchor {placement.AnchorRight})");
            _lastPlacementReason = placement.Reason;
        }
        if (placement.AnchoredToTray != _lastAnchoredToTray)
        {
            Log.Write(placement.AnchoredToTray ? "Anchored to TrayNotifyWnd" : "TrayNotifyWnd unusable; using fallback offset");
            _lastAnchoredToTray = placement.AnchoredToTray;
        }

        if (!placement.Visible)
        {
            if (IsVisible) Hide();
            return;
        }

        // Size to content (DIPs), full taskbar height.
        var heightDip = placement.Taskbar.Height / scale;
        TitleText.MaxWidth = _settings.MaxTitleWidthDip;
        ContentPanel.Measure(new Size(double.PositiveInfinity, heightDip));
        var widthDip = Math.Ceiling(ContentPanel.DesiredSize.Width);
        if (Math.Abs(Width - widthDip) > 0.5) Width = widthDip;
        if (Math.Abs(Height - heightDip) > 0.5) Height = heightDip;

        var widthPx = (int)Math.Round(widthDip * scale);
        var x = placement.AnchorRight - widthPx;
        var y = placement.Taskbar.Top;

        if (!IsVisible) Show(); // ShowActivated=false, so this doesn't steal focus

        // Position in physical pixels and re-assert topmost (the taskbar is topmost too and wins when clicked).
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => { _tracker.Invalidate(); UpdatePlacement(); });

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Color)
            Dispatcher.BeginInvoke(ApplyTheme);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _placementTimer.Stop();
        if (_winEventHook != IntPtr.Zero) UnhookWinEvent(_winEventHook);
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    // ---------------------------------------------------------------- theme

    private void ApplyTheme()
    {
        var light = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            light = key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch { /* default to dark */ }
        _lightTheme = light;

        var fg = new SolidColorBrush(light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White);
        fg.Freeze();
        ContentPanel.SetValue(TextElement.ForegroundProperty, fg);

        _hoverBrush = new SolidColorBrush(light ? Color.FromArgb(0x10, 0, 0, 0) : Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
        _hoverBrush.Freeze();
        if (Root.IsMouseOver) Hover.Background = _hoverBrush;
    }

    // ---------------------------------------------------------------- mouse

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            _dragging = true;
            _dragStartScreenX = PointToScreen(e.GetPosition(this)).X;
            _dragStartOffset = _settings.OffsetDip;
            Root.CaptureMouse();
            e.Handled = true;
        }
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var scale = GetDpiForWindow(_hwnd) / 96.0;
        var deltaPx = PointToScreen(e.GetPosition(this)).X - _dragStartScreenX;
        // Dragging left (negative delta) increases the offset from the tray.
        _settings.OffsetDip = Math.Max(-TrayGapDip, _dragStartOffset - deltaPx / scale);
        UpdatePlacement();
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            Root.ReleaseMouseCapture();
            if (!Root.IsMouseOver) Hover.Background = Brushes.Transparent;
            _settings.Save();
            e.Handled = true;
            return;
        }

        // A click on the overlay while its menu is open just closes the menu (the press closes it, so check
        // how recently), like taskbar buttons.
        if (Root.ContextMenu?.IsOpen == true || Environment.TickCount64 - _menuClosedAt < MenuDismissGraceMs)
        {
            if (Root.ContextMenu is { } m) m.IsOpen = false;
            e.Handled = true;
            return;
        }
        Clicked?.Invoke();
    }

    // ---------------------------------------------------------------- context menu

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();

        MenuItem Item(string header, Action onClick)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => onClick();
            menu.Items.Add(item);
            return item;
        }

        Item("Refresh now", () => RefreshRequested?.Invoke());
        Item("Open Google Calendar", () => OpenUrl("https://calendar.google.com/calendar/r/day"));
        menu.Items.Add(new Separator());

        _autoStartItem = new MenuItem { Header = "Start with Windows", IsCheckable = true };
        _autoStartItem.Click += (_, _) =>
        {
            try { AutoStart.Set(_autoStartItem.IsChecked); }
            catch (Exception ex) { Log.Write($"AutoStart toggle failed: {ex.Message}"); }
            _settings.AutoStartInitialized = true;
            _settings.Save();
        };
        menu.Items.Add(_autoStartItem);

        Item("Reset position", () =>
        {
            _settings.OffsetDip = 0;
            _settings.Save();
            UpdatePlacement();
        });
        menu.Items.Add(new Separator());
        Item("Sign out", () => SignOutRequested?.Invoke());
        Item("Exit", () => ExitRequested?.Invoke());

        IntPtr previousForeground = IntPtr.Zero;
        menu.Opened += (_, _) =>
        {
            _autoStartItem.IsChecked = AutoStart.IsEnabled;
            CloseAgenda();

            // The overlay never takes focus, so a click in another app wouldn't reach this menu and it would stay
            // open. Like tray icon menus, bring it to the foreground: then a click anywhere else takes the
            // foreground away, which the foreground hook (and WPF's own capture handling) turns into a close.
            previousForeground = GetForegroundWindow();
            if (PresentationSource.FromVisual(menu) is HwndSource popup)
            {
                SetForegroundWindow(popup.Handle);
                SetFocus(popup.Handle);
                Keyboard.Focus(menu); // so Esc and the arrow keys work
            }
        };
        menu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { menu.IsOpen = false; e.Handled = true; }
        };
        menu.Closed += (_, _) =>
        {
            _menuClosedAt = Environment.TickCount64;
            // Closed by Esc or picking an item: give focus back to the app that had it.
            var fg = GetForegroundWindow();
            if (previousForeground != IntPtr.Zero && (fg == IntPtr.Zero || AgendaWindow.IsOwnProcess(fg)))
                SetForegroundWindow(previousForeground);
            previousForeground = IntPtr.Zero;
        };
        return menu;
    }

    // ---------------------------------------------------------------- agenda flyout

    private AgendaWindow? _agenda;
    private bool _lightTheme;

    public bool IsAgendaOpen => _agenda is not null;

    internal void ShowAgenda(IReadOnlyList<AgendaRow> rows, string footer)
    {
        CloseAgenda();
        var agenda = new AgendaWindow(rows, footer, _lightTheme, _hwnd);
        agenda.Closed += (_, _) => { if (ReferenceEquals(_agenda, agenda)) _agenda = null; };
        _agenda = agenda;
        agenda.Show();
    }

    public void CloseAgenda()
    {
        var agenda = _agenda;
        _agenda = null;
        agenda?.CloseOnce();
    }

    /// <summary>Opens an http(s) URL in the default browser. Other schemes are refused.</summary>
    internal static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            Log.Write($"Refusing to open non-http URL: {url}");
            return;
        }
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"Failed to open URL: {ex.Message}"); }
    }
}
