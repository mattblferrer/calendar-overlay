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

    /// <summary>
    /// Timed events from about 12h ago to 7 days ahead, across the calendars the user picked. Also returns
    /// every calendar (for the Settings window) and the account's email (the primary calendar's ID).
    /// </summary>
    public async Task<FetchResult> FetchAsync(DateTimeOffset now, CancellationToken ct)
    {
        var service = _service ?? throw new AuthRequiredException("Not signed in");
        try
        {
            var all = await ListCalendarsAsync(service, ct);
            var infos = all.Select(ToInfo).ToList();
            var included = all
                .Where(c => IsIncluded(ToInfo(c), _settings.IncludeHiddenCalendars, _settings.ExcludedCalendarIds))
                .ToList();
            var palette = _eventPalette ??= await GetEventPaletteAsync(service, ct);
            var timeMin = now.AddHours(-12);
            var timeMax = now.AddDays(7);

            var perCalendar = await Task.WhenAll(included.Select(cal => ListCalendarEventsAsync(service, cal, timeMin, timeMax, ct)));
            var email = infos.FirstOrDefault(c => c.Primary)?.Id;
            return new FetchResult(BuildEvents(perCalendar, palette), infos, email is not null && email.Contains('@') ? email : null);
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
            .ToList();
    }

    private static CalendarInfo ToInfo(CalendarListEntry c) => new(
        c.Id, c.SummaryOverride ?? c.Summary ?? c.Id, Core.GoogleColors.ToWebsiteShade(c.BackgroundColor),
        VisibleInGoogle: c.Selected == true && c.Hidden != true, Primary: c.Primary == true);

    /// <summary>
    /// Calendars that are checked in Google Calendar (or all of them, with <paramref name="includeHidden"/>),
    /// minus the ones unchecked in Settings.
    /// </summary>
    internal static bool IsIncluded(CalendarInfo c, bool includeHidden, IReadOnlyCollection<string> excluded) =>
        (includeHidden || c.VisibleInGoogle) && !excluded.Contains(c.Id);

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

    /// <summary>One calendar's raw events. A calendar we can't read is skipped (empty) rather than failing the fetch.</summary>
    private static async Task<(CalendarListEntry Calendar, IList<Event> Items)> ListCalendarEventsAsync(
        CalendarService service, CalendarListEntry cal, DateTimeOffset timeMin, DateTimeOffset timeMax, CancellationToken ct)
    {
        try
        {
            return (cal, await ListEventsAsync(service, cal.Id, timeMin, timeMax, ct));
        }
        catch (GoogleApiException ex) when (IsUnreadableCalendar(ex.HttpStatusCode, ex.Error?.Errors?.FirstOrDefault()?.Reason))
        {
            // One unreadable calendar shouldn't hide the others.
            Log.Write($"Skipping calendar '{cal.Summary}': {ex.HttpStatusCode}");
            return (cal, []);
        }
    }

    /// <summary>
    /// True when the calendar itself can't be read (gone, or no access), so skipping it is right. Google also
    /// answers 403 when we're going too fast; that has to fail the whole fetch instead, so the cached list
    /// (with that calendar's events) is kept and the text dims, rather than the events silently vanishing.
    /// </summary>
    internal static bool IsUnreadableCalendar(HttpStatusCode status, string? reason) => status switch
    {
        HttpStatusCode.NotFound => true,
        HttpStatusCode.Forbidden => reason is not ("rateLimitExceeded" or "userRateLimitExceeded"
            or "quotaExceeded" or "dailyLimitExceeded"),
        _ => false,
    };

    private static async Task<List<Event>> ListEventsAsync(
        CalendarService service, string calendarId, DateTimeOffset timeMin, DateTimeOffset timeMax, CancellationToken ct)
    {
        var result = new List<Event>();
        string? pageToken = null;
        do
        {
            var req = service.Events.List(calendarId);
            req.SingleEvents = true; // expand recurring events into instances
            req.OrderBy = EventsResource.ListRequest.OrderByEnum.StartTime;
            req.TimeMinDateTimeOffset = timeMin;
            req.TimeMaxDateTimeOffset = timeMax;
            req.MaxResults = 250;
            req.ShowDeleted = false;
            req.PageToken = pageToken;
            var page = await req.ExecuteAsync(ct);
            result.AddRange(page.Items ?? []);
            pageToken = page.NextPageToken; // a busy calendar can have more than one page in 7 days
        } while (pageToken is not null);
        return result;
    }

    /// <summary>
    /// Turns each calendar's raw events into what the overlay shows: filtered, colored, one copy per meeting.
    /// </summary>
    internal static List<CalendarEvent> BuildEvents(
        IReadOnlyList<(CalendarListEntry Calendar, IList<Event> Items)> perCalendar, IReadOnlyDictionary<string, string>? palette)
    {
        // Each calendar's copy of a meeting has its own "self" attendee, so a teammate's copy of a meeting you
        // declined looks accepted. If any copy you can see is declined by you, drop them all.
        var declined = OccurrencesWhere(perCalendar, e => SelfResponse(e) == "declined");
        // Likewise an invitation answered on any copy isn't unanswered, even if another copy still says so.
        var answered = OccurrencesWhere(perCalendar, e => SelfResponse(e) is "accepted" or "tentative");

        var result = new List<(string Key, CalendarEvent Event)>();
        foreach (var (cal, items) in perCalendar)
        {
            var calendarName = cal.SummaryOverride ?? cal.Summary ?? cal.Id;
            var calendarColor = cal.BackgroundColor; // the color the user picked for this calendar, "#rrggbb"
            foreach (var e in items)
            {
                if (!ShouldShow(e)) continue;
                var start = e.Start.DateTimeDateTimeOffset!.Value;
                if (declined.Contains((MeetingKey(e), start))) continue;
                var end = e.End?.DateTimeDateTimeOffset ?? start;
                var needsResponse = SelfResponse(e) == "needsAction" && !answered.Contains((MeetingKey(e), start));
                result.Add((MeetingKey(e), new CalendarEvent(e.Id, e.Summary ?? "", start, end, calendarName, e.HtmlLink,
                    ResolveColor(e.ColorId, palette, calendarColor), MeetingLink(e), needsResponse,
                    Location: string.IsNullOrWhiteSpace(e.Location) ? null : e.Location.Trim(),
                    ShownAsFree: e.Transparency == "transparent",
                    EventType: e.EventType)));
            }
        }

        // The same meeting can show up on several calendars (yours plus a shared one); keep one copy.
        return result
            .GroupBy(x => (x.Key, x.Event.Start))
            .Select(g => g.First().Event)
            .OrderBy(e => e.Start)
            .ToList();
    }

    /// <summary>Identifies one occurrence across calendars, together with its start time.</summary>
    private static string MeetingKey(Event e) => e.ICalUID ?? e.Id;

    private static HashSet<(string, DateTimeOffset)> OccurrencesWhere(
        IReadOnlyList<(CalendarListEntry Calendar, IList<Event> Items)> perCalendar, Func<Event, bool> predicate) =>
        perCalendar
            .SelectMany(c => c.Items)
            .Where(e => predicate(e) && e.Start?.DateTimeDateTimeOffset is not null)
            .Select(e => (MeetingKey(e), e.Start.DateTimeDateTimeOffset!.Value))
            .ToHashSet();

    /// <summary>The user's own response on this copy ("accepted", "declined", "tentative", "needsAction"), if invited.</summary>
    private static string? SelfResponse(Event e) => e.Attendees?.FirstOrDefault(a => a.Self == true)?.ResponseStatus;

    private static bool IsDeclinedBySelf(Event e) => SelfResponse(e) == "declined";

    /// <summary>The Meet link, or a conferencing add-on's video entry point (Zoom, Teams). Only http(s) links.</summary>
    internal static string? MeetingLink(Event e)
    {
        var link = e.HangoutLink
            ?? e.ConferenceData?.EntryPoints?.FirstOrDefault(p => p.EntryPointType == "video" && !string.IsNullOrEmpty(p.Uri))?.Uri;
        return Uri.TryCreate(link, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? link
            : null;
    }

    internal static bool ShouldShow(Event e)
    {
        if (e.Start?.DateTimeDateTimeOffset is null) return false; // all-day
        if (e.Status == "cancelled") return false;
        if (e.EventType is not null && SkippedEventTypes.Contains(e.EventType)) return false;
        if (IsDeclinedBySelf(e)) return false;
        return true;
    }
}
