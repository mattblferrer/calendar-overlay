using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using CalendarOverlay.Calendar;
using CalendarOverlay.Core;
using CalendarOverlay.Settings;
using CalendarOverlay.Startup;

namespace CalendarOverlay;

/// <summary>What the Settings window needs from the app besides <see cref="AppSettings"/>. The controller implements it.</summary>
internal interface ISettingsHost
{
    /// <summary>Every calendar from the last sync (empty before the first one).</summary>
    IReadOnlyList<CalendarInfo> Calendars { get; }
    bool IsSignedIn { get; }
    /// <summary>Waiting for the user to finish signing in in the browser.</summary>
    bool IsSigningIn { get; }
    /// <summary>One line for the Account card, e.g. "Signed in as …" or "Not signed in".</summary>
    string AccountStatus { get; }
    /// <summary>Sign-in state, account or calendar list changed.</summary>
    event Action? StateChanged;
    /// <summary>
    /// Signs in, opening the browser if there's no stored sign-in; while one is waiting on the browser, starts it
    /// over. Without a client file, opens the setup guide.
    /// </summary>
    void SignIn();
    void SignOut();
    /// <summary>The setup guide saved a client file; <paramref name="newClient"/> if it's a different client than before.</summary>
    void ClientFileChanged(bool newClient);
    void OpenSetup();
    /// <summary>A newer release found by the daily check, if any.</summary>
    AvailableUpdate? AvailableUpdate { get; }
}

/// <summary>
/// The Settings window, opened from the overlay's right-click menu. Edits the shared <see cref="AppSettings"/> and
/// saves on every change. It also reloads when a setting changes elsewhere (menu toggles, Shift+drag).
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ISettingsHost _host;
    private bool _loading; // filling controls from settings; their change events must not save
    private bool _saving;  // our own change is being announced; don't reload over what the user is editing
    private List<CalendarInfo>? _listedCalendars;
    private readonly StackPanel[] _pages;
    // The page last shown, so reopening the window during the same run goes back to it.
    private static int s_lastPage;

    internal SettingsWindow(AppSettings settings, ISettingsHost host)
    {
        _settings = settings;
        _host = host;
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 48);

        // Same order as the sidebar items in XAML.
        _pages = [TaskbarPage, AppearancePage, FlyoutPage, CalendarsPage, FiltersPage, GeneralPage, AccountPage, AboutPage];
        Nav.SelectionChanged += (_, _) => ShowPage(Nav.SelectedIndex);
        Nav.SelectedIndex = Math.Clamp(s_lastPage, 0, _pages.Length - 1);

        Fill(TimeStyleBox, (TimeStyle.Countdown, "Countdown (25m left)"), (TimeStyle.Clock, "Clock time (until 2:30 PM)"));
        Fill(LookAheadBox, (LookAhead.Any, "Any time"), (LookAhead.Next24Hours, "Next 24 hours"), (LookAhead.Today, "Today only"));
        Fill(ThemeBox, (OverlayTheme.System, "Match Windows"), (OverlayTheme.Light, "Light"), (OverlayTheme.Dark, "Dark"));
        Fill(ClickActionBox, (EventClickAction.OpenInCalendar, "Opens it in Google Calendar"), (EventClickAction.JoinMeeting, "Joins the meeting"));
        Fill(UnansweredBox, (UnansweredEvents.Show, "Show"), (UnansweredEvents.Dim, "Show dimmed"), (UnansweredEvents.Hide, "Hide"));
        TitleWidthSlider.Minimum = AppSettings.TitleWidthMinDip;
        TitleWidthSlider.Maximum = AppSettings.TitleWidthMaxDip;
        VersionText.Text = $"Version {typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3)}";

        Reload();
        WireUp();

        _settings.Changed += OnSettingsChanged;
        _host.StateChanged += OnHostStateChanged;
        // Autostart lives in the registry, so it can change behind our back; re-read it when the window comes back.
        Activated += (_, _) => Reload();
        Closed += (_, _) =>
        {
            _settings.Changed -= OnSettingsChanged;
            _host.StateChanged -= OnHostStateChanged;
        };
    }

    private void WireUp()
    {
        OnSelected<TimeStyle>(TimeStyleBox, v => _settings.TimeStyle = v, SettingsChange.Display);
        OnSelected<int>(HeadsUpBox, v => _settings.HeadsUpMinutes = v, SettingsChange.Display);
        OnSelected<int>(JoinBox, v => _settings.JoinButtonMinutes = v, SettingsChange.Display);
        OnSelected<LookAhead>(LookAheadBox, v => _settings.LookAhead = v, SettingsChange.Display);
        OnSelected<OverlayTheme>(ThemeBox, v => _settings.Theme = v, SettingsChange.Theme);
        OnSelected<double>(FontSizeBox, v => _settings.FontSize = v, SettingsChange.Placement);
        OnSelected<int>(UpcomingCountBox, v => _settings.UpcomingEventCount = v, SettingsChange.Display);
        OnSelected<EventClickAction>(ClickActionBox, v => _settings.EventClickAction = v, SettingsChange.Display);
        OnSelected<UnansweredEvents>(UnansweredBox, v => _settings.UnansweredEvents = v, SettingsChange.Display);
        OnSelected<int>(RefreshBox, v => _settings.RefreshMinutes = v, SettingsChange.Fetch);

        OnChecked(FreeTimeBox, v => _settings.ShowFreeTime = v, SettingsChange.Display);
        OnChecked(ShowEventTimeBox, v => _settings.ShowEventTime = v, SettingsChange.Display);
        OnChecked(OverlapBox, v => _settings.ShowOverlapCount = v, SettingsChange.Display);
        OnChecked(FullscreenBox, v => _settings.HideInFullscreen = v, SettingsChange.Placement);
        OnChecked(IncludeHiddenBox, v => _settings.IncludeHiddenCalendars = v, SettingsChange.Fetch);
        OnChecked(CheckUpdatesBox, v => _settings.CheckForUpdates = v, SettingsChange.General);
        DownloadUpdateButton.Click += (_, _) => { if (_host.AvailableUpdate is { } u) OverlayWindow.OpenUrl(u.Url); };
        OnChecked(HideFreeBox, v => _settings.HideShownAsFree = v, SettingsChange.Display);
        OnChecked(HideFocusBox, v => _settings.HideFocusTime = v, SettingsChange.Display);
        OnChecked(HideOutOfOfficeBox, v => _settings.HideOutOfOffice = v, SettingsChange.Display);
        // Saved when the box loses focus or on Enter, not on every keystroke (a half-typed word would hide things).
        KeywordsBox.LostKeyboardFocus += (_, _) => CommitKeywords();
        KeywordsBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitKeywords(); };
        IncludeHiddenBox.Click += (_, _) => BuildCalendarList(force: true);
        AutoStartBox.Click += (_, _) => Save(() => AutoStart.SetByUser(AutoStartBox.IsChecked == true, _settings));

        TitleWidthSlider.ValueChanged += (_, e) =>
        {
            TitleWidthText.Text = e.NewValue.ToString("0", CultureInfo.CurrentCulture);
            if (_loading) return;
            _settings.MaxTitleWidthDip = Math.Round(e.NewValue);
            Save(SettingsChange.Placement);
        };

        OffsetBox.LostKeyboardFocus += (_, _) => CommitOffset();
        OffsetBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitOffset(); };
        ResetOffsetButton.Click += (_, _) =>
        {
            _settings.OffsetDip = 0;
            Save(SettingsChange.Placement);
            OffsetBox.Text = "0";
        };

        SignInButton.Click += (_, _) => _host.SignIn();
        SignOutButton.Click += (_, _) => _host.SignOut();
        SetupGuideButton.Click += (_, _) => _host.OpenSetup();
        OpenFolderButton.Click += (_, _) => OverlayController.OpenDataFolder();
        OpenLogButton.Click += (_, _) =>
        {
            if (!File.Exists(AppPaths.LogFile)) return;
            try { Process.Start(new ProcessStartInfo(AppPaths.LogFile) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write($"Couldn't open the log: {ex.Message}"); }
        };
    }

    private void ShowPage(int index)
    {
        if (index < 0) return;
        s_lastPage = index;
        for (var i = 0; i < _pages.Length; i++)
            _pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = Nav.Items[index] is ListBoxItem item ? AutomationProperties.GetName(item) : "";
        PageScroller.ScrollToTop();
    }

    /// <summary>Shows the current values (also after a setting changed outside this window).</summary>
    public void Reload()
    {
        _loading = true;
        try
        {
            Select(TimeStyleBox, _settings.TimeStyle);
            Select(LookAheadBox, _settings.LookAhead);
            Select(ThemeBox, _settings.Theme);
            Select(ClickActionBox, _settings.EventClickAction);
            Select(UnansweredBox, _settings.UnansweredEvents);
            FillNumbers(HeadsUpBox, [0, 1, 2, 5, 10, 15, 30], _settings.HeadsUpMinutes,
                n => n == 0 ? "Off" : n == 1 ? "1 minute before" : $"{n} minutes before");
            FillNumbers(JoinBox, [0, 5, 10, 15], _settings.JoinButtonMinutes,
                n => n == 0 ? "Off" : $"From {n} minutes before");
            FillNumbers(RefreshBox, [1, 2, 5, 10, 15, 30, 60], _settings.RefreshMinutes,
                n => n == 1 ? "Every minute" : n == 60 ? "Every hour" : $"Every {n} minutes");
            FillNumbers(FontSizeBox, [10.0, 11, 12, 13, 14, 15, 16], _settings.FontSize,
                n => n == AppSettings.DefaultFontSize ? $"{n} (default)" : n.ToString(CultureInfo.CurrentCulture));
            FillNumbers(UpcomingCountBox, Enumerable.Range(Agenda.MinUpcomingCount, Agenda.MaxUpcomingCount - Agenda.MinUpcomingCount + 1).ToArray(),
                Agenda.ClampUpcomingCount(_settings.UpcomingEventCount), n => n.ToString(CultureInfo.CurrentCulture));

            FreeTimeBox.IsChecked = _settings.ShowFreeTime;
            ShowEventTimeBox.IsChecked = _settings.ShowEventTime;
            OverlapBox.IsChecked = _settings.ShowOverlapCount;
            FullscreenBox.IsChecked = _settings.HideInFullscreen;
            IncludeHiddenBox.IsChecked = _settings.IncludeHiddenCalendars;
            CheckUpdatesBox.IsChecked = _settings.CheckForUpdates;
            HideFreeBox.IsChecked = _settings.HideShownAsFree;
            HideFocusBox.IsChecked = _settings.HideFocusTime;
            HideOutOfOfficeBox.IsChecked = _settings.HideOutOfOffice;
            if (!KeywordsBox.IsKeyboardFocusWithin)
                KeywordsBox.Text = string.Join(", ", _settings.HiddenKeywords);
            AutoStartBox.IsChecked = AutoStart.IsEnabled;

            TitleWidthSlider.Value = _settings.MaxTitleWidthDip;
            TitleWidthText.Text = _settings.MaxTitleWidthDip.ToString("0", CultureInfo.CurrentCulture);
            if (!OffsetBox.IsKeyboardFocusWithin)
                OffsetBox.Text = _settings.OffsetDip.ToString("0", CultureInfo.CurrentCulture);
        }
        finally
        {
            _loading = false;
        }
        OnHostStateChanged();
    }

    private void OnSettingsChanged(SettingsChange what)
    {
        if (!_saving) Reload();
    }

    private void OnHostStateChanged()
    {
        AccountText.Text = _host.AccountStatus;
        SignOutButton.Visibility = _host.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;
        SignInButton.Visibility = _host.IsSignedIn ? Visibility.Collapsed : Visibility.Visible;
        UpdateCard.Visibility = _host.AvailableUpdate is null ? Visibility.Collapsed : Visibility.Visible;
        if (_host.AvailableUpdate is { } update) UpdateTitle.Text = $"Version {update.Version.ToString(3)} is available";
        BuildCalendarList(force: false);
    }

    // ---------------------------------------------------------------- calendars

    /// <summary>
    /// One checkbox per calendar, primary first. Rebuilt only when the calendars themselves change (or the
    /// hidden-calendars box is toggled), so a sync finishing in the background doesn't take focus from a checkbox.
    /// </summary>
    private void BuildCalendarList(bool force)
    {
        var calendars = _host.Calendars
            .OrderByDescending(c => c.Primary)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (!force && _listedCalendars is not null && _listedCalendars.SequenceEqual(calendars)) return;
        _listedCalendars = calendars;

        CalendarList.Children.Clear();
        CalendarsEmpty.Visibility = calendars.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CalendarList.Visibility = calendars.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        foreach (var c in calendars)
        {
            var available = _settings.IncludeHiddenCalendars || c.VisibleInGoogle;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var dot = new Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            if (TryParseColor(c.Color, out var color)) dot.Fill = new SolidColorBrush(color);
            row.Children.Add(dot);
            row.Children.Add(new TextBlock { Text = c.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            if (!available)
                row.Children.Add(new TextBlock
                {
                    Text = "  unchecked in Google Calendar",
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
                });

            var box = new CheckBox
            {
                Content = row,
                IsEnabled = available,
                IsChecked = GoogleCalendarSource.IsIncluded(c, _settings.IncludeHiddenCalendars, _settings.ExcludedCalendarIds),
                Margin = new Thickness(0, 2, 0, 2),
            };
            AutomationProperties.SetName(box, c.Name);
            box.Click += (_, _) =>
            {
                _settings.ExcludedCalendarIds.Remove(c.Id);
                if (box.IsChecked != true) _settings.ExcludedCalendarIds.Add(c.Id);
                Save(SettingsChange.Fetch);
            };
            CalendarList.Children.Add(box);
        }
    }

    // ---------------------------------------------------------------- helpers

    private void Save(SettingsChange what) => Save(() => _settings.SaveAndNotify(what));

    private void Save(Action save)
    {
        _saving = true;
        try { save(); }
        finally { _saving = false; }
    }

    private void CommitOffset()
    {
        if (_loading) return;
        if (double.TryParse(OffsetBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var v) && double.IsFinite(v))
        {
            v = Math.Round(Math.Clamp(v, -OverlayWindow.TrayGapDip, AppSettings.MaxOffsetDip));
            if (v != _settings.OffsetDip)
            {
                _settings.OffsetDip = v;
                Save(SettingsChange.Placement);
            }
        }
        OffsetBox.Text = _settings.OffsetDip.ToString("0", CultureInfo.CurrentCulture); // also undoes typos
    }

    private void CommitKeywords()
    {
        if (_loading) return;
        var keywords = EventFilter.ParseKeywords(KeywordsBox.Text);
        if (!keywords.SequenceEqual(_settings.HiddenKeywords))
        {
            _settings.HiddenKeywords = keywords;
            Save(SettingsChange.Display);
        }
        KeywordsBox.Text = string.Join(", ", _settings.HiddenKeywords); // tidied: trimmed, no repeats
    }

    private static void Fill<T>(ComboBox box, params (T Value, string Label)[] items)
    {
        box.Items.Clear();
        foreach (var (value, label) in items)
            box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
    }

    /// <summary>Numeric choices; a hand-edited value that isn't one of them is added so the box still shows it.</summary>
    private static void FillNumbers<T>(ComboBox box, T[] choices, T current, Func<T, string> label) where T : struct
    {
        var values = choices.Contains(current) ? choices : choices.Append(current).Order().ToArray();
        if (box.Items.Count != values.Length || !box.Items.Cast<ComboBoxItem>().Select(i => (T)i.Tag).SequenceEqual(values))
            Fill(box, values.Select(v => (v, label(v))).ToArray());
        Select(box, current);
    }

    private static void Select<T>(ComboBox box, T value) =>
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, value));

    private void OnSelected<T>(ComboBox box, Action<T> apply, SettingsChange what) =>
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not ComboBoxItem { Tag: T value }) return;
            apply(value);
            Save(what);
        };

    private void OnChecked(CheckBox box, Action<bool> apply, SettingsChange what) =>
        box.Click += (_, _) =>
        {
            apply(box.IsChecked == true);
            Save(what);
        };

    private static bool TryParseColor(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try { color = (Color)ColorConverter.ConvertFromString(hex.Trim()); return true; }
        catch (FormatException) { return false; }
    }
}
