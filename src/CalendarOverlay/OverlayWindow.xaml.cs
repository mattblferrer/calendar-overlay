using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    /// <summary>Space between the overlay's right edge and the tray, in DIPs. OffsetDip can take it back to 0.</summary>
    internal const double TrayGapDip = 4;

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
    private MenuItem? _showTimeItem;
    // Set when the menu closes because of a mouse press on the overlay. Taskbar buttons treat that click as
    // "close the menu" only, so its release must not reopen the menu (right button) or open the flyout (left
    // button). Expires in case the release lands somewhere else.
    private long _menuClosedByPressAt;
    private const long PressReleaseWindowMs = 3000;

    public event Action? Clicked;
    public event Action? RefreshRequested;
    public event Action? SignOutRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;

    internal OverlayWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();

        _placementTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _placementTimer.Tick += (_, _) => UpdatePlacement();

        Root.MouseEnter += (_, _) => Hover.Background = _hoverBrush;
        JoinButton.MouseEnter += (_, _) => JoinButton.Background = _joinHoverBrush;
        JoinButton.MouseLeave += (_, _) => JoinButton.Background = _joinBrush;
        Root.MouseLeave += (_, _) => { if (!_dragging) Hover.Background = Brushes.Transparent; };
        Root.MouseLeftButtonDown += OnMouseLeftButtonDown;
        Root.MouseMove += OnMouseMove;
        // Capture can be taken away mid-drag (Alt-Tab, Win+D, a UAC prompt) and the button-up then goes elsewhere.
        // End the drag there too, or the overlay would keep following the mouse with no button held.
        Root.LostMouseCapture += (_, _) => EndDrag();
        Root.MouseLeftButtonUp += OnMouseLeftButtonUp;
        Root.ContextMenu = BuildContextMenu();
        // Open the menu ourselves: WPF's built-in right-click handling places it at the cursor and
        // ignores the menu's own placement.
        Root.ContextMenuOpening += (_, e) =>
        {
            e.Handled = true;
            if (ConsumeMenuDismissPress()) return; // this right-click closed the menu; don't reopen it
            if (Root.ContextMenu is { IsOpen: false } menu)
            {
                // Close the flyout first, the normal way (focus goes back to the previous app), and only then open
                // the menu, which takes the foreground just as it does with no flyout open. Opening the menu while
                // the flyout is active deactivates the flyout; it closes and Windows activates some other window,
                // which closes the menu again (a flash).
                CloseAgenda();
                menu.PlacementTarget = Root;
                menu.Placement = PlacementMode.Top;
                menu.IsOpen = true;
            }
        };
        ToolTipService.SetInitialShowDelay(Root, 400);
        ToolTipService.SetShowDuration(Root, 30_000);

        SourceInitialized += OnSourceInitialized;
        DpiChanged += (_, _) => UpdatePlacement();
        Closed += OnClosed;

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        _settings.Changed += OnSettingsChanged;

        ApplyTheme();
        ApplyFontSize();
    }

    /// <summary>Creates the HWND and starts tracking the taskbar. Call once instead of Show().</summary>
    public void Start()
    {
        new WindowInteropHelper(this).EnsureHandle();
        _placementTimer.Start();
        UpdatePlacement();
    }

    /// <param name="headsUp">The next event starts soon: tint the overlay in <paramref name="calendarColor"/>.</param>
    /// <param name="dimTitle">The event is an unanswered invitation and those are dimmed.</param>
    /// <param name="joinLink">The meeting's video link: shows the Join button, which opens it.</param>
    public void SetContent(DisplayText text, string tooltip, bool stale, string? calendarColor = null,
        bool headsUp = false, bool dimTitle = false, string? joinLink = null)
    {
        SetJoinLink(joinLink);
        SetCalendarStrip(calendarColor);
        SetHeadsUp(headsUp ? calendarColor ?? DefaultHeadsUpColor : null);
        LabelText.Text = text.Label;
        TitleText.Text = text.Title;
        TitleText.Visibility = string.IsNullOrEmpty(text.Title) ? Visibility.Collapsed : Visibility.Visible;
        TitleText.Opacity = dimTitle ? 0.6 : 1.0;
        DetailText.Text = string.IsNullOrEmpty(text.Detail) ? "" : DisplayFormatter.Separator + text.Detail;
        _twoRows = !string.IsNullOrEmpty(text.Time);
        TimeText.Text = text.Time;
        TimeText.Visibility = _twoRows ? Visibility.Visible : Visibility.Collapsed;
        SizeCalendarStrip();
        ContentPanel.Opacity = stale ? 0.55 : 1.0;

        var fullTooltip = tooltip + Environment.NewLine + Environment.NewLine + "Click for upcoming events · Shift+drag to move";
        if (!Equals(Root.ToolTip, fullTooltip))
            Root.ToolTip = fullTooltip;

        UpdatePlacement();
    }

    private string? _joinLink;
    private Brush _joinBrush = Brushes.Transparent;
    private Brush _joinHoverBrush = Brushes.Transparent;

    private void SetJoinLink(string? link)
    {
        if (link == _joinLink) return;
        _joinLink = link;
        JoinButton.Visibility = link is null ? Visibility.Collapsed : Visibility.Visible;
        JoinButton.ToolTip = link is null ? null
            : Uri.TryCreate(link, UriKind.Absolute, out var uri) ? $"Join the meeting ({uri.Host})" : "Join the meeting";
    }

    private string? _stripColor;
    private string? _headsUpColor;
    private bool _twoRows;
    private const string DefaultHeadsUpColor = "#039be5"; // Peacock, for an event without a color

    /// <summary>The strip spans one row of text, or both rows, at the current text size.</summary>
    private void SizeCalendarStrip()
    {
        var scale = _settings.FontSize / AppSettings.DefaultFontSize;
        CalendarStrip.Height = Math.Round((_twoRows ? 30 : 16) * scale);
    }

    private void ApplyFontSize()
    {
        ContentPanel.SetValue(TextElement.FontSizeProperty, _settings.FontSize);
        SizeCalendarStrip();
    }

    private void SetHeadsUp(string? hex)
    {
        if (hex == _headsUpColor) return;
        _headsUpColor = hex;
        UpdateHeadsUpBrush();
    }

    /// <summary>The event color, translucent so the text stays readable on either theme. Redone on theme changes.</summary>
    private void UpdateHeadsUpBrush()
    {
        if (_headsUpColor is null || !TryParseColor(_headsUpColor, out var c))
        {
            HeadsUp.Background = Brushes.Transparent;
            return;
        }
        c.A = _lightTheme ? (byte)0x45 : (byte)0x60;
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        HeadsUp.Background = brush;
    }

    private static bool TryParseColor(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try { color = (Color)ColorConverter.ConvertFromString(hex.Trim()); return true; }
        catch (FormatException) { return false; }
    }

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
            // The callback is queued, so the foreground may already be back with us (e.g. the menu just took it
            // from another app). Only close if another process still has it.
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && !AgendaWindow.IsOwnProcess(fg))
            {
                if (Root.ContextMenu is { IsOpen: true } menu) menu.IsOpen = false;
                CloseAgenda();
            }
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
        var placement = _tracker.Compute(_hwnd, scale, TrayGapDip + _settings.OffsetDip, _settings.HideInFullscreen);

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
        // A text change only invalidates its TextBlock. The panels above keep their cached size until a layout
        // pass reaches them, so measuring ContentPanel straight away can return the old (even empty) row 1.
        Row1.InvalidateMeasure();
        Rows.InvalidateMeasure();
        ContentPanel.InvalidateMeasure();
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

    private void OnSettingsChanged(SettingsChange what)
    {
        if (what.HasFlag(SettingsChange.Theme)) ApplyTheme();
        if (what.HasFlag(SettingsChange.Placement)) ApplyFontSize();
        UpdatePlacement();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _settings.Changed -= OnSettingsChanged;
        _placementTimer.Stop();
        if (_winEventHook != IntPtr.Zero) UnhookWinEvent(_winEventHook);
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    // ---------------------------------------------------------------- theme

    private void ApplyTheme()
    {
        var light = _settings.Theme switch
        {
            OverlayTheme.Light => true,
            OverlayTheme.Dark => false,
            _ => SystemUsesLightTheme(),
        };
        _lightTheme = light;
        UpdateHeadsUpBrush();

        var fg = new SolidColorBrush(light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White);
        fg.Freeze();
        ContentPanel.SetValue(TextElement.ForegroundProperty, fg);

        _hoverBrush = new SolidColorBrush(light ? Color.FromArgb(0x10, 0, 0, 0) : Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
        _hoverBrush.Freeze();
        if (Root.IsMouseOver) Hover.Background = _hoverBrush;

        // The Join button: a subtle pill that brightens on hover, readable on either taskbar.
        _joinBrush = Frozen(light ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
        _joinHoverBrush = Frozen(light ? Color.FromArgb(0x26, 0, 0, 0) : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        JoinButton.Background = JoinButton.IsMouseOver ? _joinHoverBrush : _joinBrush;

        // Context menu colors, matching the agenda flyout (Windows 11 flyout colors).
        if (Root.ContextMenu is { } menu)
        {
            void Set(string key, Color c)
            {
                var b = new SolidColorBrush(c);
                b.Freeze();
                menu.Resources[key] = b;
            }
            Set("MenuBg", light ? Color.FromRgb(0xF9, 0xF9, 0xF9) : Color.FromRgb(0x2C, 0x2C, 0x2C));
            Set("MenuBorder", light ? Color.FromArgb(0x1F, 0, 0, 0) : Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
            Set("MenuFg", light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White);
            Set("MenuDisabledFg", light ? Color.FromArgb(0x5C, 0, 0, 0) : Color.FromArgb(0x5D, 0xFF, 0xFF, 0xFF));
            Set("MenuHover", light ? Color.FromArgb(0x0A, 0, 0, 0) : Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
            Set("MenuPressed", light ? Color.FromArgb(0x06, 0, 0, 0) : Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));
        }
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>The Windows (taskbar) theme, which can differ from the apps theme.</summary>
    private static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch { return false; /* default to dark */ }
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
        _settings.OffsetDip = Math.Clamp(_dragStartOffset - deltaPx / scale, -TrayGapDip, AppSettings.MaxOffsetDip);
        UpdatePlacement();
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false; // first: releasing capture raises LostMouseCapture, which calls this again
        if (Root.IsMouseCaptured) Root.ReleaseMouseCapture();
        if (!Root.IsMouseOver) Hover.Background = Brushes.Transparent;
        _settings.SaveAndNotify(SettingsChange.Placement);
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            EndDrag();
            e.Handled = true;
            return;
        }

        // A click on the overlay while its menu is open just closes the menu, like taskbar buttons.
        if (Root.ContextMenu?.IsOpen == true || ConsumeMenuDismissPress())
        {
            if (Root.ContextMenu is { } m) m.IsOpen = false;
            e.Handled = true;
            return;
        }
        if (_joinLink is { } link && JoinButton.IsMouseOver)
        {
            CloseAgenda();
            OpenUrl(link);
            return;
        }
        Clicked?.Invoke();
    }

    // ---------------------------------------------------------------- context menu

    /// <summary>Shadow room around the menu card; must match MenuShadowMargin in MenuStyles.xaml.</summary>
    private const double MenuShadowMarginDip = 12;

    /// <summary>Gap between the menu (and flyout) and the top of the taskbar.</summary>
    private const double PopupGapDip = 12;

    private ContextMenu BuildContextMenu()
    {
        var styles = new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/CalendarOverlay;component/MenuStyles.xaml"),
        };
        var menu = new ContextMenu
        {
            Style = (Style)styles["Win11ContextMenu"],
            // Above the taskbar, right edge lined up with the overlay (like the agenda flyout) rather than
            // at the cursor. The horizontal offset is set once the menu's width is known.
            Placement = PlacementMode.Top,
            PlacementTarget = Root,
            VerticalOffset = MenuShadowMarginDip - PopupGapDip,
        };
        menu.Resources.MergedDictionaries.Add(styles);

        MenuItem Item(string header, Action onClick)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => onClick();
            menu.Items.Add(item);
            return item;
        }

        // First, when the daily check found a newer release (SetUpdate).
        _updateItem = Item("Update available", () => { if (_updateUrl is { } url) OpenUrl(url); });
        _updateSeparator = new Separator();
        menu.Items.Add(_updateSeparator);
        ShowUpdateItem();

        Item("Refresh now", () => RefreshRequested?.Invoke());
        Item("Open Google Calendar", () => OpenUrl("https://calendar.google.com/calendar/r/day"));
        menu.Items.Add(new Separator());

        _showTimeItem = new MenuItem { Header = "Show event time", IsCheckable = true };
        _showTimeItem.Click += (_, _) =>
        {
            _settings.ShowEventTime = _showTimeItem.IsChecked;
            _settings.SaveAndNotify(SettingsChange.Display);
        };
        menu.Items.Add(_showTimeItem);

        _autoStartItem = new MenuItem { Header = "Start with Windows", IsCheckable = true };
        _autoStartItem.Click += (_, _) => AutoStart.SetByUser(_autoStartItem.IsChecked, _settings);
        menu.Items.Add(_autoStartItem);

        Item("Reset position", () =>
        {
            _settings.OffsetDip = 0;
            _settings.SaveAndNotify(SettingsChange.Placement);
        });
        Item("Settings", () => SettingsRequested?.Invoke());
        menu.Items.Add(new Separator());
        Item("Sign out", () => SignOutRequested?.Invoke());
        Item("Exit", () => ExitRequested?.Invoke());

        IntPtr previousForeground = IntPtr.Zero;
        menu.Opened += (_, _) =>
        {
            menu.HorizontalOffset = Root.ActualWidth - menu.ActualWidth + MenuShadowMarginDip;
            _autoStartItem.IsChecked = AutoStart.IsEnabled;
            _showTimeItem.IsChecked = _settings.ShowEventTime;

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
        // A press on the overlay while the menu is open closes the menu on the press. Remember that, so the
        // release doesn't reopen the menu or open the flyout: taskbar buttons treat that click as "close" only.
        // Watched through IsOpen itself because the Closed event doesn't fire when the release reopens the menu,
        // and the press never reaches the overlay (the open menu holds the mouse capture).
        System.ComponentModel.DependencyPropertyDescriptor
            .FromProperty(ContextMenu.IsOpenProperty, typeof(ContextMenu))
            .AddValueChanged(menu, (_, _) =>
            {
                if (menu.IsOpen) return;
                var buttonDown = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0 || (GetAsyncKeyState(VK_RBUTTON) & 0x8000) != 0;
                _menuClosedByPressAt = buttonDown && IsCursorOverOverlay() ? Environment.TickCount64 : 0;
            });
        menu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { menu.IsOpen = false; e.Handled = true; }
        };
        menu.Closed += (_, _) =>
        {
            // Closed by Esc or picking an item: give focus back to the app that had it. Deferred because a menu
            // item's Click runs after the menu has closed: if it opened or restored one of our own windows
            // (Settings, the setup guide), the focus stays there. Restoring first would leave our process without
            // the foreground, and Windows then refuses to bring an existing (e.g. minimized) window forward.
            var previous = previousForeground;
            previousForeground = IntPtr.Zero;
            if (previous == IntPtr.Zero) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                var fg = GetForegroundWindow();
                if (fg == IntPtr.Zero || (AgendaWindow.IsOwnProcess(fg) && !IsAppWindow(fg)))
                    SetForegroundWindow(previous);
            });
        };
        return menu;
    }

    private MenuItem? _updateItem;
    private Separator? _updateSeparator;
    private string? _updateVersion, _updateUrl;

    /// <summary>A newer release: an "Update available" item at the top of the right-click menu opens its page.</summary>
    internal void SetUpdate(string? version, string? url)
    {
        _updateVersion = version;
        _updateUrl = url;
        ShowUpdateItem();
    }

    private void ShowUpdateItem()
    {
        if (_updateItem is null || _updateSeparator is null) return;
        var show = _updateUrl is not null ? Visibility.Visible : Visibility.Collapsed;
        _updateItem.Header = $"Update available: {_updateVersion}";
        _updateItem.Visibility = show;
        _updateSeparator.Visibility = show;
    }

    /// <summary>One of our normal windows (Settings, setup guide), not the overlay, the flyout or a popup.</summary>
    private static bool IsAppWindow(IntPtr hwnd) => HwndSource.FromHwnd(hwnd)?.RootVisual is Window { ShowInTaskbar: true };

    /// <summary>True (once) if the menu was just closed by a press on the overlay whose release is now arriving.</summary>
    private bool ConsumeMenuDismissPress()
    {
        var at = _menuClosedByPressAt;
        _menuClosedByPressAt = 0;
        return at != 0 && Environment.TickCount64 - at < PressReleaseWindowMs;
    }

    private bool IsCursorOverOverlay() =>
        GetCursorPos(out var p) && GetWindowRect(_hwnd, out var r)
        && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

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
