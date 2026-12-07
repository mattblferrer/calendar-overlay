using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Windows.Threading;
using CalendarOverlay.Calendar;
using CalendarOverlay.Core;
using CalendarOverlay.Settings;
using CalendarOverlay.Startup;
using Microsoft.Win32;

namespace CalendarOverlay;

/// <summary>
/// Owns the app state: fetches from Google on a schedule, recomputes Now/Next locally
/// every few seconds, and pushes text into the overlay window. Also opens the Settings window and gives it the
/// calendar list and account (<see cref="ISettingsHost"/>). All members run on the UI thread.
/// </summary>
internal sealed class OverlayController : ISettingsHost
{
    private enum Status { Starting, NoCredentials, SigningIn, AuthRequired, Ok, FetchFailed }

    private static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);

    private readonly OverlayWindow _window;
    private readonly AppSettings _settings;
    private readonly GoogleCalendarSource _source;
    private readonly TimeProvider _time;
    private readonly DispatcherTimer _renderTimer;
    private readonly DispatcherTimer _fetchTimer;

    private readonly DispatcherTimer _settingsRefetch;
    // First update check a minute after starting (not competing with sign-in), then once a day.
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private AvailableUpdate? _update;

    private List<CalendarEvent> _events = [];
    private List<CalendarInfo> _calendars = [];
    private string? _accountEmail;
    private SettingsWindow? _settingsWindow;
    private DateTimeOffset? _lastSuccess;
    private Status _status = Status.Starting;
    private string? _lastError;
    private CalendarEvent? _shownEvent;

    // One Google operation at a time: sign-in, fetch or sign-out. A refresh that finds one running is skipped.
    // Sign-out cancels the running one and waits for it, so a late result can't undo the sign-out.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _operationCts;
    // Set when the calendar choice changed while a Google operation was running; that fetch may have used the old
    // choice, so another one follows it.
    private bool _refreshQueued;

    public OverlayController(OverlayWindow window, AppSettings settings, TimeProvider time)
    {
        _window = window;
        _settings = settings;
        _time = time;
        _source = new GoogleCalendarSource(settings);

        _renderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _renderTimer.Tick += (_, _) => Render();

        _fetchTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(Math.Max(1, settings.RefreshMinutes)) };
        _fetchTimer.Tick += async (_, _) => await RefreshAsync();

        // Ticking several calendars in a row should cause one refetch, not one per click.
        _settingsRefetch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _settingsRefetch.Tick += async (_, _) =>
        {
            _settingsRefetch.Stop();
            await RefreshAsync(queueIfBusy: true);
        };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(24);
            await CheckForUpdateAsync();
        };

        _window.Clicked += OnClicked;
        _window.RefreshRequested += async () => await RefreshAsync();
        _window.SignOutRequested += async () => await SignOutAsync(clearData: true);
        _window.SettingsRequested += OpenSettings;
        _settings.Changed += OnSettingsChanged;

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
    }

    public async Task StartAsync()
    {
        if (EventCache.Load() is { } cache)
        {
            _events = cache.Events;
            _calendars = cache.Calendars ?? [];
            _accountEmail = cache.AccountEmail;
            _lastSuccess = cache.FetchedAt;
        }

        _renderTimer.Start();
        _fetchTimer.Start();
        _updateTimer.Start();
        Render();

        // Not set up: show the setup guide. Set up but signed out, the overlay says "sign in required" instead.
        // The browser only opens when the user asks; a stored sign-in is reused silently.
        if (GoogleCalendarSource.FindCredentialsFile() is null)
            OpenSetup();
        await SignInAndRefreshAsync(interactive: false);
    }

    public void Stop()
    {
        _renderTimer.Stop();
        _fetchTimer.Stop();
        _settingsRefetch.Stop();
        _updateTimer.Stop();
        _settings.Changed -= OnSettingsChanged;
        _settingsWindow?.Close();
        _setupWindow?.Close();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.TimeChanged -= OnTimeChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
    }

    // ---------------------------------------------------------------- fetching

    /// <param name="interactive">
    /// May open the browser. Otherwise only a stored sign-in is used; without one the overlay asks to sign in.
    /// </param>
    private async Task SignInAndRefreshAsync(bool interactive = true)
    {
        if (!_gate.Wait(0)) return;
        try
        {
            if (GoogleCalendarSource.FindCredentialsFile() is null)
            {
                SetStatus(Status.NoCredentials);
                return;
            }
            if (!interactive && !GoogleCalendarSource.HasStoredToken())
            {
                SetStatus(Status.AuthRequired);
                return;
            }

            SetStatus(Status.SigningIn);
            using var cts = new CancellationTokenSource(SignInTimeout);
            _operationCts = cts;
            await _source.SignInAsync(cts.Token);

            EnableAutoStartByDefault();
        }
        catch (OperationCanceledException)
        {
            Log.Write("Sign-in timed out or was abandoned");
            SetStatus(Status.AuthRequired);
            return;
        }
        catch (Exception ex)
        {
            Log.Write($"Sign-in failed: {ex}");
            _lastError = ex.Message;
            // Offline at boot (autostart before Wi-Fi connects) is not an auth problem; retry on the next tick.
            var offline = ex is HttpRequestException || ex.InnerException is HttpRequestException;
            SetStatus(ex is MissingCredentialsException ? Status.NoCredentials
                : offline ? Status.FetchFailed
                : Status.AuthRequired);
            return;
        }
        finally
        {
            _operationCts = null;
            _gate.Release();
        }

        await RefreshAsync();
    }

    /// <param name="queueIfBusy">
    /// If another Google operation is running, fetch again after it instead of skipping (calendar choice changed).
    /// </param>
    private async Task RefreshAsync(bool queueIfBusy = false)
    {
        if (_gate.CurrentCount == 0)
        {
            if (queueIfBusy) _refreshQueued = true;
            return;
        }
        if (!_source.IsSignedIn)
        {
            // Credentials may have been added since the last attempt. Never pop a browser unprompted.
            if (_status is Status.NoCredentials || (_status is not Status.AuthRequired && GoogleCalendarSource.HasStoredToken()))
                await SignInAndRefreshAsync(interactive: false);
            return;
        }

        if (!_gate.Wait(0)) return;
        _refreshQueued = false; // this fetch reads the current settings
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            _operationCts = cts;
            var now = _time.GetUtcNow();
            var result = await _source.FetchAsync(now, cts.Token);
            _events = result.Events;
            _calendars = result.Calendars;
            _accountEmail = result.AccountEmail;
            _lastSuccess = now;
            _lastError = null;
            EventCache.Save(new EventCacheData(now, result.Events, result.Calendars, result.AccountEmail));
            SetStatus(Status.Ok);
            Log.Write($"Fetched {result.Events.Count} events");
        }
        catch (AuthRequiredException ex)
        {
            Log.Write($"Auth required: {ex.InnerException?.Message ?? ex.Message}");
            _lastError = ex.Message;
            SetStatus(Status.AuthRequired);
        }
        catch (Exception ex)
        {
            Log.Write($"Fetch failed: {ex.Message}");
            _lastError = ex is OperationCanceledException ? "Timed out" : ex.Message;
            SetStatus(Status.FetchFailed);
        }
        finally
        {
            _operationCts = null;
            _gate.Release();
        }

        if (_refreshQueued)
        {
            _refreshQueued = false;
            await RefreshAsync();
        }
    }

    /// <summary>
    /// Deletes the token. With <paramref name="clearData"/> (the menu's Sign out) the events and cache go too;
    /// without it (re-signing in after the token died) the last events stay on screen, dimmed.
    /// </summary>
    private async Task SignOutAsync(bool clearData)
    {
        _operationCts?.Cancel(); // a sign-in waiting on the browser, or a fetch in flight
        await _gate.WaitAsync();
        try
        {
            await _source.SignOutAsync();
            if (clearData)
            {
                _events = [];
                _calendars = [];
                _accountEmail = null;
                _lastSuccess = null;
                EventCache.Delete();
            }
            _lastError = null;
            SetStatus(Status.AuthRequired);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void EnableAutoStartByDefault() // runs after every successful sign-in
    {
        // Only for the installed copy; a dev build in bin\Debug shouldn't register itself.
        if (!Installer.IsInstalledCopy) return;
        try
        {
            if (_settings.AutoStartInitialized)
            {
                // The user already chose. If they chose "on" but the entry launches some other
                // copy (e.g. toggled from a dev build), point it back at the installed exe.
                var registered = AutoStart.RegisteredPath;
                if (registered is not null && !AutoStart.IsEnabled)
                {
                    AutoStart.Set(true);
                    Log.Write($"Autostart repointed from {registered}");
                }
                return;
            }
            AutoStart.Set(true);
            _settings.AutoStartInitialized = true;
            _settings.SaveAndNotify(SettingsChange.General);
            Log.Write("Autostart enabled");
        }
        catch (Exception ex)
        {
            Log.Write($"Could not enable autostart: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- system events

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        // The network is usually not back yet the instant we resume.
        _window.Dispatcher.BeginInvoke(async () =>
        {
            Render();
            await Task.Delay(TimeSpan.FromSeconds(5));
            await RefreshAsync();
        });
    }

    private void OnTimeChanged(object? sender, EventArgs e) =>
        _window.Dispatcher.BeginInvoke(() =>
        {
            TimeZoneInfo.ClearCachedData();
            CultureInfo.CurrentCulture.ClearCachedData();
            Render();
        });

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable && _status is Status.FetchFailed)
            _window.Dispatcher.BeginInvoke(async () => await RefreshAsync());
    }

    // ---------------------------------------------------------------- rendering

    private void SetStatus(Status status)
    {
        _status = status;
        Render();
        StateChanged?.Invoke();
    }

    private void OnSettingsChanged(SettingsChange what)
    {
        if (what.HasFlag(SettingsChange.Fetch))
        {
            _fetchTimer.Interval = TimeSpan.FromMinutes(Math.Max(1, _settings.RefreshMinutes));
            _settingsRefetch.Stop();
            _settingsRefetch.Start();
        }
        if (what.HasFlag(SettingsChange.General))
        {
            if (!_settings.CheckForUpdates) SetUpdate(null);
            else if (_update is null) _ = CheckForUpdateAsync();
        }
        Render();
    }

    // ---------------------------------------------------------------- updates

    private bool _checkingForUpdate;

    private async Task CheckForUpdateAsync()
    {
        if (!_settings.CheckForUpdates || _checkingForUpdate) return;
        _checkingForUpdate = true;
        try
        {
            var update = await Updates.CheckAsync(CancellationToken.None);
            if (_settings.CheckForUpdates) SetUpdate(update); // may have been turned off meanwhile
        }
        catch (Exception ex)
        {
            Log.Write($"Update check failed: {ex}"); // never worth an error on screen
        }
        finally
        {
            _checkingForUpdate = false;
        }
    }

    private void SetUpdate(AvailableUpdate? update)
    {
        if (update == _update) return;
        _update = update;
        if (update is not null) Log.Write($"Update available: {update.Version.ToString(3)}");
        _window.SetUpdate(update?.Version.ToString(3), update?.Url);
        StateChanged?.Invoke();
    }

    public AvailableUpdate? AvailableUpdate => _update;

    private void Render()
    {
        var now = _time.GetUtcNow();
        var tz = TimeZoneInfo.Local;
        var culture = CultureInfo.CurrentCulture;
        var syncLine = _lastSuccess is { } ls
            ? $"Last synced {TimeZoneInfo.ConvertTime(ls, tz).ToString("t", culture)}"
            : "Not synced yet";

        // States with no usable events show a status message instead.
        if (_events.Count == 0 || _lastSuccess is null)
        {
            switch (_status)
            {
                case Status.NoCredentials:
                    _shownEvent = null;
                    _window.SetContent(new DisplayText("Calendar: setup needed", "", ""),
                        "Calendar Overlay isn't connected to Google Calendar yet.\nClick to open the setup guide.", stale: true);
                    return;
                case Status.AuthRequired:
                    _shownEvent = null;
                    _window.SetContent(new DisplayText("Calendar: sign in required", "", ""),
                        "Click to sign in to Google Calendar." + ErrorSuffix(), stale: true);
                    return;
                case Status.FetchFailed when _lastSuccess is null:
                    // Never synced and can't reach Google (e.g. autostart before Wi-Fi is up). Don't claim the
                    // calendar is empty.
                    _shownEvent = null;
                    _window.SetContent(new DisplayText("Calendar: offline", "", ""),
                        "Couldn't reach Google Calendar. It retries on its own, or click to try now." + ErrorSuffix(), stale: true);
                    return;
                case Status.Starting or Status.SigningIn when _lastSuccess is null:
                    _shownEvent = null;
                    _window.SetContent(new DisplayText("Calendar: signing in…", "", ""),
                        "Waiting for Google sign-in to finish in your browser.", stale: true);
                    return;
            }
        }

        var view = OverlayView.Build(_events, now, tz, culture, _settings.DisplayOptions);
        _shownEvent = view.Shown;

        // Stale if a fetch failed, sign-in lapsed, or no successful fetch for over two refresh intervals.
        var staleAfter = TimeSpan.FromMinutes(Math.Max(1, _settings.RefreshMinutes) * 2 + 1);
        var stale = _status is Status.FetchFailed or Status.AuthRequired
            || _lastSuccess is null
            || now - _lastSuccess.Value > staleAfter;

        // The tooltip describes the next event even when the text doesn't (free time, or past the look-ahead).
        var tip = new StringBuilder(BuildTooltip(view.Selection, now, tz, culture));
        if (view.DimTitle) tip.Append("\nYou haven't responded to this invitation.");
        tip.Append("\n\n").Append(syncLine);
        if (_status is Status.AuthRequired) tip.Append("\nSign-in expired: click to sign in again.");
        else if (_status is Status.FetchFailed) tip.Append("\nCouldn't refresh: ").Append(_lastError);

        _window.SetContent(view.Text, tip.ToString(), stale, _shownEvent?.Color, view.HeadsUp, view.DimTitle, view.JoinLink);
    }

    private string ErrorSuffix() => _lastError is null ? "" : $"\n\n({_lastError})";

    internal static string BuildTooltip(Selection selection, DateTimeOffset now, TimeZoneInfo tz, CultureInfo culture)
    {
        string Range(CalendarEvent e)
        {
            var s = TimeZoneInfo.ConvertTime(e.Start, tz);
            var en = TimeZoneInfo.ConvertTime(e.End, tz);
            var startText = s.Date == TimeZoneInfo.ConvertTime(now, tz).Date
                ? s.ToString("t", culture)
                : s.ToString("ddd ", culture) + s.ToString("t", culture);
            return $"{startText} – {en.ToString("t", culture)}";
        }

        string Describe(CalendarEvent e) =>
            $"{DisplayFormatter.CleanTitle(e.Title)}\n{Range(e)} · {e.CalendarName}"
            + (Agenda.OneLine(e.Location) is { } where ? $"\n{where}" : "");

        switch (selection)
        {
            case CurrentSelection c:
                var sb = new StringBuilder(Describe(c.Event));
                if (c.Overlapping.Count > 0)
                {
                    sb.Append("\n\nAlso happening now:");
                    foreach (var o in c.Overlapping)
                        sb.Append($"\n• {DisplayFormatter.CleanTitle(o.Title)} (until {TimeZoneInfo.ConvertTime(o.End, tz).ToString("t", culture)})");
                }
                return sb.ToString();
            case NextSelection n:
                return Describe(n.Event);
            default:
                return "Nothing scheduled in the next 7 days.";
        }
    }

    private async void OnClicked()
    {
        switch (_status)
        {
            case Status.NoCredentials:
                OpenSetup();
                return;
            case Status.AuthRequired:
                // Drop the dead token so the broker goes to the browser instead of reusing it.
                await SignOutAsync(clearData: false);
                await SignInAndRefreshAsync();
                return;
            case Status.FetchFailed when _lastSuccess is null:
                if (_source.IsSignedIn) await RefreshAsync();
                else await SignInAndRefreshAsync();
                return;
        }

        // Left click toggles the agenda flyout (what's on now plus the next few events; how many is a setting).
        if (_window.IsAgendaOpen)
        {
            _window.CloseAgenda();
            return;
        }

        var now = _time.GetUtcNow();
        var tz = TimeZoneInfo.Local;
        var culture = CultureInfo.CurrentCulture;
        var rows = Agenda.Build(_events, now, tz, culture, Agenda.ClampUpcomingCount(_settings.UpcomingEventCount),
            _settings.EventClickAction, _settings.UnansweredEvents, _settings.EventFilter);

        var footer = _lastSuccess is { } ls
            ? $"Synced {TimeZoneInfo.ConvertTime(ls, tz).ToString("t", culture)}"
            : "Not synced yet";
        if (_status is Status.FetchFailed) footer = "Offline · " + footer;

        _window.ShowAgenda(rows, footer);
    }

    // ---------------------------------------------------------------- settings window

    private void OpenSettings()
    {
        _window.CloseAgenda();
        if (_settingsWindow is { } open)
        {
            if (open.WindowState == System.Windows.WindowState.Minimized) open.WindowState = System.Windows.WindowState.Normal;
            open.Activate();
            return;
        }

        // No Owner: an owned window always sits above its owner, and the overlay is topmost.
        var window = new SettingsWindow(_settings, this);
        window.Closed += (_, _) => { if (ReferenceEquals(_settingsWindow, window)) _settingsWindow = null; };
        _settingsWindow = window;
        window.Show();
        window.Activate();
    }

    public event Action? StateChanged;

    public IReadOnlyList<CalendarInfo> Calendars => _calendars;

    public string? AccountEmail => _accountEmail;

    public bool IsSignedIn => _source.IsSignedIn;

    public bool IsSigningIn => _status is Status.SigningIn && !_source.IsSignedIn;

    public string AccountStatus => _status switch
    {
        Status.NoCredentials => "Not set up yet. The setup guide walks you through it.",
        Status.SigningIn or Status.Starting when !_source.IsSignedIn => "Signing in… finish in your browser",
        Status.AuthRequired => "Not signed in",
        _ when _source.IsSignedIn => _accountEmail is null ? "Signed in" : $"Signed in as {_accountEmail}",
        _ => "Not signed in",
    };

    /// <summary>Same as clicking the overlay when it asks to sign in or set up.</summary>
    public async void SignIn()
    {
        if (GoogleCalendarSource.FindCredentialsFile() is null)
        {
            OpenSetup();
            return;
        }
        // A sign-in still waiting on the browser (its tab closed, or left behind another window) holds the operation
        // gate until it times out. Asking again cancels it and starts over.
        if (_status is Status.SigningIn) await CancelRunningOperationAsync();
        // Only drop the token when it's dead (it would be reused instead of asking the browser). Offline at boot,
        // the stored token is fine and signing in just retries with it.
        if (_status is Status.AuthRequired) await SignOutAsync(clearData: false);
        await SignInAndRefreshAsync();
    }

    private async Task CancelRunningOperationAsync()
    {
        _operationCts?.Cancel();
        await _gate.WaitAsync(); // the cancelled operation releases it on its way out
        _gate.Release();
    }

    public async void SignOut() => await SignOutAsync(clearData: true);

    public async void ClientFileChanged(bool newClient)
    {
        // A stored sign-in belongs to the client that made it; with a different client it would fail at the next
        // token refresh. Drop it (and the old account's data) so the guide's Sign in starts fresh.
        if (newClient && (_source.IsSignedIn || GoogleCalendarSource.HasStoredToken()))
        {
            Log.Write("New client file: signing out of the old client");
            await SignOutAsync(clearData: true);
            return;
        }
        // Picks up the new file without opening the browser: the guide's Sign in step does that.
        if (_status is Status.NoCredentials) await SignInAndRefreshAsync(interactive: false);
        else StateChanged?.Invoke();
    }

    // ---------------------------------------------------------------- setup guide

    private SetupWindow? _setupWindow;

    public void OpenSetup()
    {
        _window.CloseAgenda();
        if (_setupWindow is { } open)
        {
            if (open.WindowState == System.Windows.WindowState.Minimized) open.WindowState = System.Windows.WindowState.Normal;
            open.Activate();
            return;
        }

        // No Owner, like Settings: the overlay is topmost.
        var window = new SetupWindow(this);
        window.OpenSettingsRequested += OpenSettings;
        window.Closed += (_, _) => { if (ReferenceEquals(_setupWindow, window)) _setupWindow = null; };
        _setupWindow = window;
        window.Show();
        window.Activate();
    }

    internal static void OpenDataFolder()
    {
        AppPaths.EnsureDataDir();
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataDir}\"") { UseShellExecute = true });
    }
}
