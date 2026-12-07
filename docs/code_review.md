# Code reviews

A running log of code reviews for this repo, newest first. Every review gets an entry, including ones that found nothing. When a finding is fixed or dismissed later, update its status here rather than adding a new entry.

Don't put personal calendar data (event titles, calendar names or IDs, emails) in findings. Describe the case generically.

## Entry format

```markdown
## YYYY-MM-DD: <short scope>

- **Scope:** <commit range, branch, PR, or files reviewed>
- **Reviewer:** <who or what ran the review, e.g. /code-review medium>
- **Summary:** <one or two sentences>

| # | Severity | Location | Finding | Status |
| --- | --- | --- | --- | --- |
| 1 | important / pre-existing / nit | `path/File.cs:123` | What's wrong and when it happens | open / fixed in `abc1234` / won't fix: <reason> |

<Optional notes: follow-ups, things checked and found fine.>
```

Severity:
- **important**: a bug the change introduces or makes worse.
- **pre-existing**: a bug that was already there.
- **nit**: minor or stylistic.

## Reviews

## 2026-12-07: settings, icon, CI and setup guide

- **Scope:** `a86d641..347f7fe` on `setup-guide` (event time row, CI, Settings window and its pages, app icon, first-run setup guide)
- **Reviewer:** Claude, manual read of the diff; finding 4 reproduced with a throwaway test
- **Summary:** No regressions in the overlay's selection, fetching or window rules. Three issues in the new sign-in/setup paths, three minor ones, and one more the user reported during the review (7). All fixed. Interactive flows (browser sign-in, file picker) were only checked by reading the code and offscreen renders, not on the desktop.

| # | Severity | Location | Finding | Status |
| --- | --- | --- | --- | --- |
| 1 | important | `SetupWindow.xaml.cs` Sign in; `OverlayController.SignIn` | If the user closes the browser tab without finishing, the sign-in waits out its 5-minute timeout. Meanwhile the guide's button is disabled, and Sign in in Settings or on the overlay does nothing (the operation gate is busy). | fixed in `FIXCOMMIT`: `SignIn()` while one is waiting cancels it and starts over; the guide's button reads "Restart sign-in" |
| 2 | important | `CredentialsFile.Import`, `OverlayController.ClientFileChanged` | Saving a different client file keeps the token from the old client. The app keeps using it until a refresh fails, then shows "sign in required" and needs a second sign-in. | fixed in `FIXCOMMIT`: `Import` reports a different client ID and the controller signs out of the old client |
| 3 | important | `SettingsWindow.xaml` Setup guide card | Says the guide is for "set up again or switch accounts", but while signed in the guide's Sign in is disabled and it has no sign-out, so it can't switch accounts. | fixed in `FIXCOMMIT`: the guide's Sign in step has Sign out when signed in; the card text no longer promises switching |
| 4 | nit | `AppSettings.LenientEnumConverter` | An object or array where an enum is expected (`"Theme": {}`) isn't skipped; System.Text.Json throws "read too much or not enough" and the whole file falls back to defaults, which the converter exists to prevent. | fixed in `FIXCOMMIT`: the converter skips the whole value (tested) |
| 5 | nit | `OverlayController.EnableAutoStartByDefault` | Uses `Save()` instead of `SaveAndNotify(General)`, against the settings rule; an open Settings window shows Start with Windows off until it's refocused. | fixed in `FIXCOMMIT` |
| 6 | nit | `OverlayWindow.xaml.cs` Shift+drag | The drag doesn't clamp to `MaxOffsetDip` (3000) like Settings and `Parse` do, so on a display wider than that the overlay jumps on the next start. | fixed in `FIXCOMMIT` |
| 7 | important | `OverlayWindow.xaml.cs` menu `Closed` | Reported by the user: right-click → Settings with the Settings window minimized didn't bring it forward. The menu's `Closed` handler gave the foreground back to the previous app before the item's `Click` ran, so the app no longer had the foreground and Windows refused to restore the window. | fixed in `FIXCOMMIT`: the focus restore is deferred and skipped when the foreground is one of our own app windows |

Checked and fine: look-ahead/heads-up/free-time precedence in `OverlayView`, unanswered handling across calendar copies, calendar include/exclude, refetch queueing, flyout height cap, the settings clamps, CI workflow, no personal data in the diff.

## 2026-12-04: full review of `src/`

- **Scope:** everything under `src/` at `c48f8b3` (no diff; first review of the codebase)
- **Reviewer:** /code-review (default level), findings checked against the code before fixing
- **Summary:** Five real bugs (one of them also reported by the user) and three minor robustness issues. All fixed. The `IsOpen` press detection's 3 s expiry was looked at and is a fallback, not the timing window CLAUDE.md forbids.

| # | Severity | Location | Finding | Status |
| --- | --- | --- | --- | --- |
| 1 | pre-existing | `OverlayWindow.xaml.cs` (menu `Opened`, foreground hook) | With the flyout open, right-clicking the overlay flashes the menu shut. Closing the flyout from the menu's `Opened` made Windows activate another app right after the menu took the foreground, and the hook closed the menu. | fixed in `3e2a46b`: flyout closes before the menu opens; the hook only closes popups if another process still has the foreground |
| 2 | pre-existing | `OverlayController.cs` `SignOutAsync` | Sign-out didn't wait for a running fetch or sign-in. A late fetch could restore events and `cache.json` after sign-out, or leave the status `FetchFailed` with no token, where nothing retries and clicking doesn't sign in. | fixed in `3e2a46b`: one operation at a time; sign-out cancels the running one and waits for it |
| 3 | pre-existing | `GoogleCalendarSource.cs` per-calendar catch | Every 403 skipped the calendar, including rate-limit 403s, so its events vanished while the fetch counted as successful and overwrote the cache. | fixed in `3e2a46b`: only 404 and non-rate-limit 403 skip a calendar (`IsUnreadableCalendar`, tested) |
| 4 | pre-existing | `GoogleCalendarSource.cs` `ShouldShow` / dedupe | A meeting declined on your calendar still showed via another visible calendar's copy, because each copy has its own `Self` attendee and dedupe ran after filtering. | fixed in `3e2a46b`: `BuildEvents` drops every copy of an occurrence declined on any calendar (tested) |
| 5 | pre-existing | `GoogleCalendarSource.cs` `ListEventsAsync` | `MaxResults = 100` with no paging: busy calendars lost events later in the week. | fixed in `3e2a46b`: pages through `NextPageToken` (250 per page) |
| 6 | nit | `OverlayController.cs` `Render` | Never synced and offline (autostart before Wi-Fi) showed "No upcoming events", which looks like an empty calendar. | fixed in `3e2a46b`: shows "Calendar: offline"; click retries |
| 7 | nit | `OverlayWindow.xaml.cs` Shift+drag | Losing mouse capture mid-drag (Alt-Tab, Win+D) left `_dragging` set, so the overlay kept following the mouse. | fixed in `3e2a46b`: `LostMouseCapture` ends the drag and saves the offset |
| 8 | nit | `EventCache.cs`, `AppSettings.cs` | A hand-edited `null` list (`Events`, `ExcludedCalendarIds`) threw on every render or fetch. | fixed in `3e2a46b`: null lists read as empty (tested) |

Checked after fixing: 95 unit tests pass; installed copy republished; guarded click test 11/11 plus a new flyout-then-right-click test 3/3; a live fetch with paging returned the expected events.
