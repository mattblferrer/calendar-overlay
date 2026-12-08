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
    internal const string CalendarUrl = "https://calendar.google.com/calendar/r/day";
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
        strip.Background = Ui.BrushFromHex(row.Color);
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
                FontFamily = Ui.IconFont,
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
        Ui.OpenUrl(url);
        CloseOnce();
    }

    // ---------------------------------------------------------------- theme

    private void ApplyTheme(bool light)
    {
        // The Windows 11 flyout colors, same as the right-click menu.
        var p = FlyoutPalette.For(light);
        Foreground = Ui.Frozen(p.Foreground);
        Card.Background = Ui.Frozen(p.Background);
        Card.BorderBrush = Ui.Frozen(p.Border);
        Divider.Background = Card.BorderBrush;
        Resources["HoverBrush"] = Ui.Frozen(p.Hover);
        Resources["PressedBrush"] = Ui.Frozen(p.Pressed);
        Resources["FocusBrush"] = Ui.Frozen(p.Focus);
        Resources["ScrollThumbBrush"] = Ui.Frozen(p.ScrollThumb);
    }

    private static void AutomationName(DependencyObject d, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(d, name);

    // ---------------------------------------------------------------- window plumbing

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        // Keep it out of Alt-Tab.
        ChangeExStyle(new WindowInteropHelper(this).Handle, add: WS_EX_TOOLWINDOW, remove: WS_EX_APPWINDOW);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PositionAboveAnchor();
        Activate();
        Keyboard.Focus(this);
        PlayOpenAnimation();
    }

    /// <summary>
    /// Where the visible card's bottom-right corner goes (physical pixels): right edge lined up with the overlay,
    /// bottom just above the taskbar, both inside the work area.
    /// </summary>
    private bool TryGetCardCorner(out int right, out int bottom, out RECT work, out double scale)
    {
        right = bottom = 0;
        work = default;
        scale = GetScale(_anchorHwnd);
        if (!GetWindowRect(_anchorHwnd, out var anchor) || !TryGetMonitorInfo(_anchorHwnd, out var mi)) return false;
        work = mi.rcWork;
        var gapPx = (int)Math.Round(GapAboveTaskbarDip * scale);
        right = Math.Min(anchor.Right, work.Right - gapPx);
        bottom = Math.Min(anchor.Top, work.Bottom) - gapPx;
        return true;
    }

    private void PositionAboveAnchor()
    {
        if (!TryGetCardCorner(out var cardRight, out var cardBottom, out var work, out var scale)) return;
        // The visible card sits inside the window's shadow margin.
        var marginPx = (int)Math.Round(ShadowMarginDip * scale);
        var x = Math.Max(work.Left, cardRight + marginPx - (int)Math.Round(ActualWidth * scale));
        var y = Math.Max(work.Top, cardBottom + marginPx - (int)Math.Round(ActualHeight * scale));
        SetWindowPos(new WindowInteropHelper(this).Handle, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// With many events (the count is a setting, and events in progress come on top) the flyout could be taller
    /// than the space above the taskbar. Cap the window there; the event list then scrolls.
    /// </summary>
    private void LimitHeightToScreen()
    {
        if (!TryGetCardCorner(out _, out var cardBottom, out var work, out var scale)) return;
        // The card may reach the top of the work area.
        var availableDip = (cardBottom - work.Top) / scale;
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
}
