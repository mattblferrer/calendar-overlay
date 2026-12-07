# CLAUDE.md

Guidance for working in this repo. The README is the user-facing doc (setup, usage, files); this file is for whoever changes the code.

## What this is

A Windows 11 overlay that shows the current Google Calendar event (`Now: Title · 25m left`) or the next one (`Next: Title · in 1h 10m`) on the taskbar, just left of the system tray. Windows 11 has no supported way to put content *inside* the taskbar (deskbands are gone), so the app is a small borderless, topmost, non-activating WPF window drawn over the empty part of it. Most of the difficulty is window behavior; the calendar logic is small.

Scope decisions from the original plan: Google Calendar API (read-only, all visible calendars), primary taskbar only, horizontal taskbar only, placed left of the tray.

## Commands

Run from the repo root in PowerShell.

```powershell
dotnet test                                   # all unit tests
dotnet run --project src/CalendarOverlay      # dev run (signs in on first run)

# Install/update the real copy. Stop the running one first or publish can't overwrite the exe.
Get-Process CalendarOverlay -ErrorAction SilentlyContinue | Stop-Process
dotnet publish src/CalendarOverlay -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "$env:LOCALAPPDATA\Programs\CalendarOverlay"
& "$env:LOCALAPPDATA\Programs\CalendarOverlay\CalendarOverlay.exe"
```

Use `$env:LOCALAPPDATA`, never `%LOCALAPPDATA%`, in PowerShell (it isn't expanded and creates a literal folder in the repo).

Stack: C# / WPF on .NET 10 (`net10.0-windows`), PerMonitorV2 DPI manifest, `Google.Apis.Calendar.v3` + `Google.Apis.Auth`, xUnit. P/Invoke is hand-written in `Interop/NativeMethods.cs` (no generator dependency).

## Architecture

```
App.xaml.cs            single-instance mutex, creates the window and controller
OverlayController      fetch schedule, status, rendering, tooltip, left-click → flyout
OverlayWindow          the taskbar window: placement, z-order, theme, mouse, right-click menu
AgendaWindow           left-click flyout (now + next N events, N = UpcomingEventCount)
SettingsWindow         right-click → Settings: Fluent-themed window that edits AppSettings
MenuStyles.xaml        Windows 11 styling for the right-click menu
Interop/               TaskbarTracker (taskbar/tray rects, auto-hide, fullscreen), NativeMethods
Calendar/              GoogleCalendarSource (OAuth, fetch, filter, colors), EventCache, CalendarEvent
Core/                  pure logic: EventSelector, DisplayFormatter, Agenda, GoogleColors
Settings/, Startup/    settings.json, paths, log, HKCU Run autostart
```

- **Keep `Core/` pure.** No WPF, Win32 or I/O; "now" is passed in. The controller gets a `TimeProvider` so selection and formatting can be tested deterministically. New display logic goes in `Core/` with tests.
- The window knows nothing about calendars; the controller pushes text, tooltip, stale flag and color into it (`SetContent`, `ShowAgenda`).
- Runtime data lives only in `%LOCALAPPDATA%\CalendarOverlay\` (`credentials.json`, `token\`, `settings.json`, `cache.json`, `overlay.log`). Nothing runtime goes in the repo or next to the exe.

## Behavior rules (don't regress these)

**Selection and text** (`Core/`)
- Intervals are start-inclusive, end-exclusive: at a back-to-back boundary the new event wins.
- Several events in progress: show the one ending soonest, plus `+N` for the others.
- Otherwise the earliest event starting after now. Past 24 hours, show `Mon 9:00` instead of a countdown.
- Durations round **up** (`<1m`, `25m`, `1h`, `1h 10m`), so "in 1m" never shows after an event started.

**Fetching and filtering** (`Calendar/`)
- All calendars that are selected and not hidden in Google Calendar, minus `ExcludedCalendarIds`. `SingleEvents=true`, window now−12h to now+7d.
- Drop all-day events, `cancelled`, events the user declined (`Self` attendee), and `workingLocation`/`birthday` types. Dedupe the same meeting across calendars (iCalUID + start). Each calendar's copy has its own `Self`, so a meeting declined on any copy is dropped from all of them.
- Page through `Events.List` (`NextPageToken`). A calendar that answers 404, or 403 for access, is skipped; a 403 rate-limit/quota reason fails the whole fetch so the cache is kept instead of losing that calendar's events.
- Fetch every `RefreshMinutes` (5), on resume from sleep and when the network returns; re-render every 5 s. On failure keep the cached list and dim the text (stale); auth failure shows "sign in required" and clicking signs in. Never synced and offline shows "Calendar: offline", not "No upcoming events".
- One Google operation at a time (the controller's `_gate`): a refresh that finds sign-in or a fetch running is skipped; sign-out cancels the running one and waits for it, so a late result can't undo it.
- Strip color: the event's own color, else its calendar's. The API reports Google's *classic* palette; `GoogleColors` maps it to the website's modern shades. Custom colors pass through.

**Window behavior** (`OverlayWindow`, `TaskbarTracker`)
- `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, `WM_MOUSEACTIVATE → MA_NOACTIVATE`: never in Alt-Tab, never takes focus. Background is `#01000000` (not fully transparent) so the whole area takes clicks.
- Positioned with `SetWindowPos` in **physical pixels** (convert DIPs by the window's DPI), right edge at `TrayNotifyWnd`'s left minus a gap, with a fixed-offset fallback if the tray rect looks wrong.
- Clicking the taskbar raises it above us, so topmost is re-asserted on a `EVENT_SYSTEM_FOREGROUND` hook and a 1 s tick. The tick also recovers from resolution/DPI/taskbar changes; `TaskbarCreated` handles Explorer restarts.
- Hide when the taskbar is auto-hidden and slid out, or a fullscreen app is in front (`SHQueryUserNotificationState`, or the foreground window covers the monitor).
  - Start, Search, Alt-Tab and Task View are **not** fullscreen apps. Start/Search are `Windows.UI.Core.CoreWindow`, which real UWP apps also use, so they're matched by owning process.
  - With auto-hide on, maximized windows cover the whole monitor, so the window-rect test is skipped and the overlay follows the taskbar.
- Theme from `HKCU\...\Themes\Personalize\SystemUsesLightTheme`, re-read on `UserPreferenceChanged`.

**Popups** (non-obvious; keep the comments when editing)
- The overlay never activates, so a plain WPF context menu wouldn't see clicks in other apps and would stay open. The menu brings itself to the foreground when it opens (like tray menus) and closes when another process takes the foreground (the same hook). On close, focus goes back to the app that had it.
- A press on the overlay while the menu is open closes it on the press; that press's release must not reopen the menu or open the flyout. This is detected by watching `ContextMenu.IsOpen` (the open menu holds mouse capture and its `Closed` event doesn't fire if the release reopens it). Don't replace it with a timing window.
- The menu is opened manually in `ContextMenuOpening` (WPF's default places it at the cursor). Menu and flyout sit 12 DIP above the taskbar, right-aligned with the overlay.
- The flyout activates (so Esc and outside clicks work), closes on `Deactivated`, Esc, or a second click on the overlay. Its height is capped to the space above the taskbar and the event list scrolls past that.
- Right-click with the flyout open closes the flyout *before* opening the menu. Closing it from the menu's `Opened` instead makes Windows activate another app right after the menu takes the foreground, and the menu flashes shut.
- The foreground hook's callback is queued, so it re-checks `GetForegroundWindow()` and only closes the popups if another process still has the foreground.

**Settings window**
- A normal app window (taskbar button, Alt-Tab, takes focus) with `ThemeMode="System"` (WPF Fluent), unlike the overlay and its popups. One instance; opening it again activates it.
- No `Owner`: owned windows always sit above their owner, and the overlay is topmost.
- Changes save immediately (no OK/Cancel). Options that are also menu toggles stay in step: the menu calls `Reload()`, and the window re-reads on `Activated`.
- Ranges the window offers are enforced on load too (`AppSettings.Parse` clamps), since `settings.json` can be edited by hand.

**Autostart**
- On by default after the first sign-in, only for the installed copy in `%LOCALAPPDATA%\Programs\CalendarOverlay`. The installed copy repoints a Run entry that points at another build (e.g. `bin\Debug`).

## Hard rules

- **Never ship, embed or reference anyone's OAuth client.** Every user creates their own Google Cloud project (Personal mode) and puts `credentials.json` in their own `%LOCALAPPDATA%\CalendarOverlay\`. The app only reads it from there. Scope stays `calendar.readonly`.
- **No personal calendar data in the repo**: no real event titles, calendar names or IDs, emails, time zones or tokens in code, tests, docs or commit messages. Tests use generic placeholders ("Standup", "Class", "Cal") and Google's standard palette values. Check before committing.
- Keep the README in sync when behavior, settings, files or layout change (the "Using it" table and "Project layout" especially).

## Workflow

- Commits: no `Co-Authored-By: Claude` or other Claude attribution. Work on a branch, fast-forward merge into `main`, and only push when asked.
- Before merging: `dotnet test` passes, and the installed copy is republished and checked if the change is visible.
- CI (`.github/workflows/ci.yml`, `windows-latest`) builds, tests (with a TRX and coverage summary) and publishes the exe as an artifact on every push, on PRs into `main` and on manual runs. Keep it green. If the publish command, solution or project paths change, update the workflow too.
- **Code reviews are recorded in [`docs/code_review.md`](../docs/code_review.md).** Append an entry for every review (date, scope, findings with severity and status). Update the status when a finding is fixed or dismissed.

## Testing

- Unit tests (`tests/CalendarOverlay.Tests/`) cover `Core/`, event filtering, colors, tooltip and the shell-overlay classifier. Anything pure gets a test.
- Window behavior can't be unit tested. Check it on the real desktop, and use `overlay.log` (`Placement: <reason>` lines say why it hid). Manual checklist from the plan: click taskbar and Start (stays on top), Alt-Tab (not listed), never takes focus, fullscreen video/game (hides), auto-hide (follows taskbar), 100/125/150% scaling, light/dark, restart `explorer.exe`, sleep/resume, Wi-Fi off (stale dimming), reboot (autostart).
- If you drive the desktop with synthetic input, guard it: use a topmost stand-in window, check `WindowFromPoint` belongs to the overlay or the stand-in before every click, and only send keys while one of them has the foreground. Unguarded clicks have landed in the user's browser before.
- Windows 11 ignores `ABM_SETSTATE` for auto-hide; it's stored in `HKCU\...\Explorer\StuckRects3` (byte 8: `03` on, `02` off) and needs an Explorer restart.
- Use the Google Calendar MCP tools to compare the overlay against the real calendar. Test events you create must have no attendees or reminders, and must be deleted afterwards.
