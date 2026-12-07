using System.Windows;
using CalendarOverlay.Core;
using CalendarOverlay.Settings;
using CalendarOverlay.Startup;

namespace CalendarOverlay;

/// <summary>
/// The Settings window, opened from the overlay's right-click menu. Edits the shared <see cref="AppSettings"/>
/// and saves on every change. Some options are also toggles in the menu; <see cref="Reload"/> keeps the two in step.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private bool _loading;

    /// <summary>A setting that changes what the overlay shows was changed.</summary>
    public event Action? DisplayOptionsChanged;

    internal SettingsWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();

        UpcomingCountBox.ItemsSource = Enumerable.Range(Agenda.MinUpcomingCount, Agenda.MaxUpcomingCount - Agenda.MinUpcomingCount + 1).ToList();
        Reload();

        UpcomingCountBox.SelectionChanged += (_, _) =>
        {
            if (_loading || UpcomingCountBox.SelectedItem is not int count) return;
            _settings.UpcomingEventCount = count;
            _settings.Save();
        };
        ShowEventTimeBox.Click += (_, _) =>
        {
            _settings.ShowEventTime = ShowEventTimeBox.IsChecked == true;
            _settings.Save();
            DisplayOptionsChanged?.Invoke();
        };
        AutoStartBox.Click += (_, _) => AutoStart.SetByUser(AutoStartBox.IsChecked == true, _settings);

        // Autostart lives in the registry, so it can change behind our back; re-read it when the window comes back.
        Activated += (_, _) => Reload();
    }

    /// <summary>Shows the current values (e.g. after the same option was toggled from the right-click menu).</summary>
    public void Reload()
    {
        _loading = true;
        try
        {
            UpcomingCountBox.SelectedItem = Agenda.ClampUpcomingCount(_settings.UpcomingEventCount);
            ShowEventTimeBox.IsChecked = _settings.ShowEventTime;
            AutoStartBox.IsChecked = AutoStart.IsEnabled;
        }
        finally
        {
            _loading = false;
        }
    }
}
