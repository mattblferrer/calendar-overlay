using System.Net;
using CalendarOverlay.Settings;
using Google;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;
using Google.Apis.Util.Store;

namespace CalendarOverlay.Calendar;

/// <summary>Credentials file is missing, so OAuth can't start.</summary>
internal sealed class MissingCredentialsException(string message) : Exception(message);

/// <summary>The stored token is missing, revoked or expired; the user has to sign in again.</summary>
internal sealed class AuthRequiredException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Read-only Google Calendar access: OAuth sign-in plus fetching and filtering events.</summary>
internal sealed class GoogleCalendarSource
{
    private static readonly string[] Scopes = [CalendarService.Scope.CalendarReadonly];
    private const string TokenUser = "user";
    private static readonly HashSet<string> SkippedEventTypes = ["workingLocation", "birthday"];

    private readonly AppSettings _settings;
    private CalendarService? _service;
    private UserCredential? _credential;

    /// <summary>Event colorId → "#rrggbb". Google's palette is fixed, so it's fetched once.</summary>
    private IReadOnlyDictionary<string, string>? _eventPalette;

    public GoogleCalendarSource(AppSettings settings) => _settings = settings;

    public bool IsSignedIn => _service is not null;

    /// <summary>
    /// The OAuth client is read only from the current user's %LOCALAPPDATA%\CalendarOverlay.
    /// It is deliberately never bundled with the app or looked up next to the exe: every user
    /// brings their own Google Cloud project, so no one's sign-ins or API quota run through
    /// someone else's project.
    /// </summary>
    public static string? FindCredentialsFile() =>
        File.Exists(AppPaths.CredentialsFile) ? AppPaths.CredentialsFile : null;

    public static bool HasStoredToken() =>
        Directory.Exists(AppPaths.TokenDir) && Directory.EnumerateFiles(AppPaths.TokenDir).Any();

    /// <summary>
    /// Uses the stored token if there is one; otherwise opens the browser for consent
    /// and waits (up to the cancellation token) for the user to finish.
    /// </summary>
    public async Task SignInAsync(CancellationToken ct)
    {
        var path = FindCredentialsFile()
            ?? throw new MissingCredentialsException($"No credentials.json found in {AppPaths.DataDir}");

        GoogleClientSecrets secrets;
        await using (var stream = File.OpenRead(path))
            secrets = await GoogleClientSecrets.FromStreamAsync(stream, ct);

        _credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
            secrets.Secrets, Scopes, TokenUser, ct, new FileDataStore(AppPaths.TokenDir, fullPath: true));

        _service = new CalendarService(new BaseClientService.Initializer
        {
            HttpClientInitializer = _credential,
            ApplicationName = "CalendarOverlay",
        });
        Log.Write("Signed in to Google Calendar");
    }

    /// <summary>Revokes the token (best effort) and deletes the local token store.</summary>
    public async Task SignOutAsync()
    {
        if (_credential is not null)
        {
            try { await _credential.RevokeTokenAsync(CancellationToken.None); }
            catch (Exception ex) { Log.Write($"Token revoke failed (deleting locally anyway): {ex.Message}"); }
        }
        _credential = null;
        _service?.Dispose();
        _service = null;
        try { if (Directory.Exists(AppPaths.TokenDir)) Directory.Delete(AppPaths.TokenDir, recursive: true); }
        catch (Exception ex) { Log.Write($"Failed to delete token store: {ex.Message}"); }
        Log.Write("Signed out");
    }

    /// <summary>Timed events from about 12h ago to 7 days ahead, across all visible calendars.</summary>
    public async Task<List<CalendarEvent>> FetchAsync(DateTimeOffset now, CancellationToken ct)
    {
        var service = _service ?? throw new AuthRequiredException("Not signed in");
        try
        {
            var calendars = await ListCalendarsAsync(service, ct);
            var palette = _eventPalette ??= await GetEventPaletteAsync(service, ct);
            var timeMin = now.AddHours(-12);
            var timeMax = now.AddDays(7);

            var perCalendar = await Task.WhenAll(calendars.Select(async cal =>
            {
                try
                {
                    return await ListEventsAsync(service, cal, palette, timeMin, timeMax, ct);
                }
                catch (GoogleApiException ex) when (ex.HttpStatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                {
                    // One unreadable calendar shouldn't hide the others.
                    Log.Write($"Skipping calendar '{cal.Summary}': {ex.HttpStatusCode}");
                    return [];
                }
            }));

            // The same meeting can show up on several calendars (yours plus a shared one); keep one copy.
            return perCalendar
                .SelectMany(x => x)
                .GroupBy(x => (x.Key, x.Event.Start))
                .Select(g => g.First().Event)
                .OrderBy(e => e.Start)
                .ToList();
        }
        catch (TokenResponseException ex)
        {
            throw new AuthRequiredException("Google sign-in expired or was revoked", ex);
        }
        catch (GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.Unauthorized)
        {
            throw new AuthRequiredException("Google rejected the stored token", ex);
        }
    }

    private async Task<List<CalendarListEntry>> ListCalendarsAsync(CalendarService service, CancellationToken ct)
    {
        var result = new List<CalendarListEntry>();
        string? pageToken = null;
        do
        {
            var req = service.CalendarList.List();
            req.PageToken = pageToken;
            var page = await req.ExecuteAsync(ct);
            result.AddRange(page.Items ?? []);
            pageToken = page.NextPageToken;
        } while (pageToken is not null);

        return result
            .Where(c => c.Deleted != true)
            .Where(c => c.AccessRole != "freeBusyReader") // no titles available
            .Where(c => _settings.IncludeHiddenCalendars || (c.Selected == true && c.Hidden != true))
            .Where(c => !_settings.ExcludedCalendarIds.Contains(c.Id))
            .ToList();
    }

    /// <summary>
    /// Google's event color palette. Returns null (not cached, retried next fetch) if it can't be
    /// loaded; events then fall back to their calendar's color.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>?> GetEventPaletteAsync(CalendarService service, CancellationToken ct)
    {
        try
        {
            var colors = await service.Colors.Get().ExecuteAsync(ct);
            return (colors.Event__ ?? new Dictionary<string, ColorDefinition>())
                .Where(kv => !string.IsNullOrEmpty(kv.Value?.Background))
                .ToDictionary(kv => kv.Key, kv => kv.Value.Background);
        }
        catch (GoogleApiException ex)
        {
            Log.Write($"Couldn't load event colors, using calendar colors: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// The event's own color if it has one Google knows, otherwise its calendar's color,
    /// converted to the shade the Google Calendar website shows.
    /// </summary>
    internal static string? ResolveColor(string? eventColorId, IReadOnlyDictionary<string, string>? palette, string? calendarColor) =>
        Core.GoogleColors.ToWebsiteShade(
            !string.IsNullOrEmpty(eventColorId) && palette is not null && palette.TryGetValue(eventColorId, out var c)
                ? c
                : calendarColor);

    private static async Task<List<(string Key, CalendarEvent Event)>> ListEventsAsync(
        CalendarService service, CalendarListEntry cal, IReadOnlyDictionary<string, string>? palette,
        DateTimeOffset timeMin, DateTimeOffset timeMax, CancellationToken ct)
    {
        var req = service.Events.List(cal.Id);
        req.SingleEvents = true; // expand recurring events into instances
        req.OrderBy = EventsResource.ListRequest.OrderByEnum.StartTime;
        req.TimeMinDateTimeOffset = timeMin;
        req.TimeMaxDateTimeOffset = timeMax;
        req.MaxResults = 100;
        req.ShowDeleted = false;

        var events = await req.ExecuteAsync(ct);
        var calendarName = cal.SummaryOverride ?? cal.Summary ?? cal.Id;
        var calendarColor = cal.BackgroundColor; // the color the user picked for this calendar, "#rrggbb"
        var result = new List<(string, CalendarEvent)>();

        foreach (var e in events.Items ?? [])
        {
            if (!ShouldShow(e)) continue;
            var start = e.Start.DateTimeDateTimeOffset!.Value;
            var end = e.End?.DateTimeDateTimeOffset ?? start;
            result.Add((e.ICalUID ?? e.Id, new CalendarEvent(e.Id, e.Summary ?? "", start, end, calendarName, e.HtmlLink,
                ResolveColor(e.ColorId, palette, calendarColor))));
        }
        return result;
    }

    internal static bool ShouldShow(Event e)
    {
        if (e.Start?.DateTimeDateTimeOffset is null) return false; // all-day
        if (e.Status == "cancelled") return false;
        if (e.EventType is not null && SkippedEventTypes.Contains(e.EventType)) return false;
        var self = e.Attendees?.FirstOrDefault(a => a.Self == true);
        if (self?.ResponseStatus == "declined") return false;
        return true;
    }
}
