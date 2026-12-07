using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CalendarOverlay.Core;
using static CalendarOverlay.Interop.NativeMethods;

namespace CalendarOverlay;

/// <summary>
/// Flyout listing what's on now and the next few events, shown above the overlay on left click.
/// It takes focus while open (so Esc and outside clicks work) and closes as soon as it loses it.
/// </summary>
public partial class AgendaWindow : Window
{
    private const string CalendarUrl = "https://calendar.google.com/calendar/r/day";
    private const double GapAboveTaskbarDip = 12;
    private const double ShadowMarginDip = 16; // must match Card's Margin in XAML

    private readonly IntPtr _anchorHwnd;
    private readonly IntPtr _previousForeground;
    private bool _closing;

    /// <param name="anchorHwnd">The overlay window; the flyout's right edge lines up with it.</param>
    internal AgendaWindow(IReadOnlyList<AgendaRow> rows, string footer, bool light, IntPtr anchorHwnd)
    {
        _anchorHwnd = anchorHwnd;
        _previousForeground = GetForegroundWindow();
        InitializeComponent();

        ApplyTheme(light);
        LimitHeightToScreen();
        FooterText.Text = footer;
        FooterText.ToolTip = footer;
        OpenCalendarButton.Click += (_, _) => Open(CalendarUrl);

        foreach (var row in rows)
            Rows.Children.Add(BuildRow(row));
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Deactivated += (_, _) => CloseOnce();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; CloseOnce(); }
        };
        Closed += OnClosed;
    }

    public void CloseOnce()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    private UIElement BuildRow(AgendaRow row)
    {
        var grid = new Grid { MinHeight = 38 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var strip = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 2, 10, 2) };
        if (TryParseColor(row.Color, out var c)) strip.Background = Frozen(c);
        Grid.SetColumn(strip, 0);
        grid.Children.Add(strip);

        // Unanswered invitations are dimmed when that's the setting (Agenda decides).
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Opacity = row.Dimmed ? 0.6 : 1.0 };
        text.Children.Add(new TextBlock
        {
            Text = row.Title,
            FontSize = 13,
            FontWeight = row.IsNow ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = $"{row.When}{DisplayFormatter.Separator}{row.CalendarName}",
            Opacity = 0.7,
            Margin = new Thickness(0, 1, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (row.Location is { } location)
        {
            // A third line with a pin, like Google Calendar; long addresses end in "…" (the tooltip has it all).
            var where = new StackPanel { Orientation = Orientation.Horizontal, Opacity = 0.7, Margin = new Thickness(0, 1, 0, 0) };
            where.Children.Add(new TextBlock
            {
                Text = "", // MapPin
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 5, 0),
            });
            where.Children.Add(new TextBlock { Text = location, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            text.Children.Add(where);
        }
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var relative = new TextBlock
        {
            Text = row.Relative,
            Opacity = row.IsNow ? 1.0 : 0.7,
            FontWeight = row.IsNow ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 2, 0),
        };
        Grid.SetColumn(relative, 2);
        grid.Children.Add(relative);

        var button = new Button
        {
            Style = (Style)FindResource("RowButton"),
            Padding = new Thickness(10, 6, 10, 6),
            Content = grid,
            ToolTip = $"{row.Title}\n{row.When}\n{row.CalendarName}"
                + (row.Location is { } loc ? $"\n{loc}" : "")
                + (row.Dimmed ? "\nYou haven't responded" : "")
                + (row.OpensMeeting ? "\n\nClick to join the meeting" : ""),
        };
        AutomationName(button, $"{row.Title}, {row.When}, {row.CalendarName}" + (row.Location is { } at ? $", {at}" : ""));
        button.Click += (_, _) => Open(row.Link ?? CalendarUrl);
        return button;
    }

    private void Open(string url)
    {
        OverlayWindow.OpenUrl(url);
        CloseOnce();
    }

    // ---------------------------------------------------------------- theme

    private void ApplyTheme(bool light)
    {
        // Close to the Windows 11 flyout colors.
        var fg = light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White;
        var card = light ? Color.FromRgb(0xF9, 0xF9, 0xF9) : Color.FromRgb(0x2C, 0x2C, 0x2C);
        var border = light ? Color.FromArgb(0x1F, 0, 0, 0) : Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF);
        var hover = light ? Color.FromArgb(0x0A, 0, 0, 0) : Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF);
        var pressed = light ? Color.FromArgb(0x06, 0, 0, 0) : Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF);
        var focus = light ? Color.FromArgb(0xE4, 0, 0, 0) : Colors.White;

        Foreground = Frozen(fg);
        Card.Background = Frozen(card);
        Card.BorderBrush = Frozen(border);
        Divider.Background = Frozen(border);
        Resources["HoverBrush"] = Frozen(hover);
        Resources["PressedBrush"] = Frozen(pressed);
        Resources["FocusBrush"] = Frozen(focus);
        Resources["ScrollThumbBrush"] = Frozen(light ? Color.FromArgb(0x72, 0, 0, 0) : Color.FromArgb(0x8B, 0xFF, 0xFF, 0xFF));
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static bool TryParseColor(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try { color = (Color)ColorConverter.ConvertFromString(hex.Trim()); return true; }
        catch (FormatException) { return false; }
    }

    private static void AutomationName(DependencyObject d, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(d, name);

    // ---------------------------------------------------------------- window plumbing

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        // Keep it out of Alt-Tab.
        var hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr((ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PositionAboveAnchor();
        Activate();
        Keyboard.Focus(this);
        PlayOpenAnimation();
    }

    /// <summary>Right edge lined up with the overlay, bottom just above the taskbar (physical pixels).</summary>
    private void PositionAboveAnchor()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(_anchorHwnd, out var anchor)) return;

        var monitor = MonitorFromWindow(_anchorHwnd, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi)) return;

        var dpi = GetDpiForWindow(_anchorHwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var widthPx = (int)Math.Round(ActualWidth * scale);
        var heightPx = (int)Math.Round(ActualHeight * scale);
        var marginPx = (int)Math.Round(ShadowMarginDip * scale);
        var gapPx = (int)Math.Round(GapAboveTaskbarDip * scale);

        // The visible card sits inside the window's shadow margin.
        var cardRight = Math.Min(anchor.Right, mi.rcWork.Right - gapPx);
        var cardBottom = Math.Min(anchor.Top, mi.rcWork.Bottom) - gapPx;
        var x = Math.Max(mi.rcWork.Left, cardRight + marginPx - widthPx);
        var y = Math.Max(mi.rcWork.Top, cardBottom + marginPx - heightPx);

        SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// With many events (the count is a setting, and events in progress come on top) the flyout could be taller
    /// than the space above the taskbar. Cap the window there; the event list then scrolls.
    /// </summary>
    private void LimitHeightToScreen()
    {
        if (!GetWindowRect(_anchorHwnd, out var anchor)) return;
        var monitor = MonitorFromWindow(_anchorHwnd, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi)) return;

        var dpi = GetDpiForWindow(_anchorHwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        // Same card bottom as PositionAboveAnchor; the card may reach the top of the work area.
        var cardBottomPx = Math.Min(anchor.Top, mi.rcWork.Bottom) - GapAboveTaskbarDip * scale;
        var availableDip = (cardBottomPx - mi.rcWork.Top) / scale;
        if (availableDip > 0) MaxHeight = availableDip + ShadowMarginDip; // the bottom shadow margin hangs below the card
    }

    private void PlayOpenAnimation()
    {
        if (!SystemParameters.ClientAreaAnimation) return; // "Animation effects" turned off in Windows
        var duration = TimeSpan.FromMilliseconds(170);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        SlideIn.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, duration) { EasingFunction = ease });
        Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        // If nothing else took focus (closed with Esc), hand it back to the app that had it.
        var fg = GetForegroundWindow();
        if (_previousForeground != IntPtr.Zero && (fg == IntPtr.Zero || IsOwnProcess(fg)))
            SetForegroundWindow(_previousForeground);
    }

    internal static bool IsOwnProcess(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid == (uint)Environment.ProcessId;
    }
}
