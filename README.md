# Calendar Overlay

[![CI](https://github.com/mattblferrer/calendar-overlay/actions/workflows/ci.yml/badge.svg)](https://github.com/mattblferrer/calendar-overlay/actions/workflows/ci.yml)

A small Windows 11 overlay that sits on the taskbar, just left of the system tray, and shows your current Google Calendar event, or the next one:

```
Now: Thesis work · 25m left
Next: Class · in 1h 10m
```

Windows 11 has no supported way to put custom content *inside* the taskbar, so this is a borderless, always-on-top, non-activating window drawn over the empty part of it.

## What it shows

- **Now:** the event in progress, with time left. If several overlap, it shows the one ending soonest and adds `+N` for the others (they're listed in the tooltip).
- **Next:** the soonest upcoming event, with a countdown. More than 24 hours away, it shows the day and time instead (`Mon 9:00 AM`).
- **Event time (optional):** turn on **Show event time** in the right-click menu to add a second row with the event's time range:

  ```
  Now: Code review · 2m left
  7:30 PM to 8:00 PM
  ```

  The day is added when the event isn't today (`Sat 9:00 AM to 10:00 AM`).
- **Left out:**
  - all-day events
  - cancelled events
  - invites you declined
  - working-location and birthday entries
  - calendars you've hidden in Google Calendar
- It fetches from Google every 5 minutes and right after waking from sleep. The countdown updates locally between fetches. If Google can't be reached, it keeps showing the last good data, dimmed.

## Setup

### 1. Install the .NET 10 SDK

```
winget install Microsoft.DotNet.SDK.10
```

### 2. Create your own Google OAuth client (one time)

> **Everyone who runs this needs their own Google Cloud project.** No OAuth client ships with the app, and the app only reads `credentials.json` from your own `%LOCALAPPDATA%`. Don't share your `credentials.json`, and don't ask to borrow someone else's. That way your sign-ins and API usage go through your project only. It's free for personal use.

Use **Personal mode**. It's meant for apps where you're the only user. A Personal mode app needs no Google verification, never shows the "unverified app" warning, and only the Google account that created it can sign in ([Google's docs](https://support.google.com/cloud/answer/13464323)). If some of your calendars live on another Google account (school, work), share them with this account in Google Calendar. They'll then show up like any other calendar.

1. Open the Personal mode onboarding page, <https://console.cloud.google.com/auth/overview/personal>, signed in with the Google account whose calendar you want to show. Follow it to create a new project in Personal mode.
   > Personal mode can only be chosen when the project is created. An existing project can't be switched to it, and a Personal mode project can never be shared or converted later.
2. In that project, enable the **Google Calendar API** (APIs & Services → Library).
3. Go to **Google Auth Platform → Clients → Create client → Desktop app**, and download the JSON.
4. Save it as:

   ```
   %LOCALAPPDATA%\CalendarOverlay\credentials.json
   ```

   This is the only place the app looks. It's outside the repo and outside the install folder, so it never gets committed or copied along with a build.

The app only asks for `calendar.readonly`.

### 3. Build and run

```
dotnet test
dotnet run --project src/CalendarOverlay
```

The first run opens your browser to sign in. After that, the token is stored in `%LOCALAPPDATA%\CalendarOverlay\token\` and is refreshed silently.

### 4. Install (start with Windows)

Run these in **PowerShell** (the default in Windows Terminal), from the repo root:

```powershell
Get-Process CalendarOverlay -ErrorAction SilentlyContinue | Stop-Process   # close any running copy first
dotnet publish src/CalendarOverlay -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "$env:LOCALAPPDATA\Programs\CalendarOverlay"
& "$env:LOCALAPPDATA\Programs\CalendarOverlay\CalendarOverlay.exe"
```

> Use `$env:LOCALAPPDATA`, not `%LOCALAPPDATA%`. PowerShell doesn't expand `%...%`, so `dotnet publish` would create a folder literally named `%LOCALAPPDATA%` inside the repo.

The installed copy turns on **Start with Windows** after its first successful sign-in. You can turn it off from the right-click menu or **Settings**. If it was turned on from a `dotnet run` build, the installed copy points it back at itself the next time it starts.

### Continuous integration

Every push, every pull request into `main`, and a manual **Run workflow** trigger the [CI workflow](.github/workflows/ci.yml) on a Windows runner. It builds the solution in Release, runs the tests, and publishes the exe with the same flags as the install command above. The run page shows a test summary and a code coverage summary.

Each run keeps two artifacts:

- **`CalendarOverlay-win-x64`**: the published `CalendarOverlay.exe`. To use it instead of building locally, extract it into `%LOCALAPPDATA%\Programs\CalendarOverlay\`. It needs the .NET 10 Desktop Runtime and your own `credentials.json`, the same as a local build.
- **`test-results`**: the `.trx` test results, the raw coverage file and an HTML coverage report.

## Using it

| Action | Result |
| --- | --- |
| Hover | Tooltip with full title, time range, calendar, overlapping events, last sync time |
| Click | Shows a flyout with what's on now and the next 5 events (change the number in **Settings**); click one to open it in Google Calendar. If it's asking you to sign in or set up, clicking does that instead. Click outside or press Esc to close. |
| Shift + drag | Moves it left/right; the offset is remembered |
| Right-click | Refresh now · Open Google Calendar · Show event time · Start with Windows · Reset position · Settings · Sign out · Exit |

**Settings** opens a window with the number of upcoming events in the flyout (1 to 10; events in progress are always listed too), **Show event time** and **Start with Windows**. Changes apply and save right away.

It hides itself while a fullscreen app (video, game, presentation) is in front, and while an auto-hidden taskbar is tucked away. Start, Search, Alt-Tab and Task View don't hide it.

## Files

Everything lives in `%LOCALAPPDATA%\CalendarOverlay\`, and none of it is in the repo:

| File | Purpose |
| --- | --- |
| `credentials.json` | Your OAuth client (you provide this) |
| `token\` | Your Google refresh token. Delete it or use **Sign out** to sign out |
| `settings.json` | Settings: refresh interval, excluded calendar IDs, offset, title width, `+N` toggle, event time row, flyout event count |
| `cache.json` | Last successful fetch |
| `overlay.log` | Diagnostics (placement changes, fetch errors) |

### `settings.json`

```json
{
  "RefreshMinutes": 5,
  "ExcludedCalendarIds": ["en.usa#holiday@group.v.calendar.google.com"],
  "IncludeHiddenCalendars": false,
  "OffsetDip": 0,
  "MaxTitleWidthDip": 220,
  "ShowOverlapCount": true,
  "ShowEventTime": false,
  "UpcomingEventCount": 5
}
```

Restart the app after editing it by hand. `UpcomingEventCount` outside 1 to 10 is pulled into that range.

## Project layout

```
CalendarOverlay.slnx                solution (src + tests)
.claude/
  CLAUDE.md                         guidance for working on the code: architecture, behavior rules, workflow
.github/workflows/
  ci.yml                            GitHub Actions: build, test, coverage, publish on every push
docs/
  code_review.md                    log of code reviews and their findings
src/CalendarOverlay/
  App.xaml.cs                       single instance, startup
  OverlayController.cs              fetch schedule, status, rendering, tooltip, left-click flyout
  OverlayWindow.xaml(.cs)           the window: placement, z-order, theme, mouse, right-click menu
  AgendaWindow.xaml(.cs)            left-click flyout: what's on now and the next few events
  SettingsWindow.xaml(.cs)          Settings window (right-click → Settings)
  MenuStyles.xaml                   Windows 11 styling for the right-click menu
  Interop/TaskbarTracker.cs         finds Shell_TrayWnd / TrayNotifyWnd; auto-hide and fullscreen detection
  Interop/NativeMethods.cs          P/Invoke
  Calendar/GoogleCalendarSource.cs  OAuth, fetching, filtering, event colors
  Calendar/EventCache.cs            offline cache
  Core/EventSelector.cs             pure Now/Next selection
  Core/DisplayFormatter.cs          pure text formatting
  Core/Agenda.cs                    pure flyout rows (now + next N)
  Core/GoogleColors.cs              maps Google's API colors to the shades the website shows
  Settings/                         settings.json, data paths, log
  Startup/AutoStart.cs              Start with Windows (HKCU Run key)
  Assets/CalendarOverlay.ico        app icon (exe, Settings window)
tools/make_icon.py                  draws the app icon (Python + Pillow); rerun after changing it
tests/CalendarOverlay.Tests/        xUnit tests for selection, formatting, filtering, colors, flyout rows, tooltip
```

## Troubleshooting

- **Overlay is in the wrong spot.** Shift+drag it, or check `overlay.log`. If it says `TrayNotifyWnd unusable; using fallback offset`, this Windows build doesn't expose the tray window, and the overlay falls back to a fixed offset from the right edge.
- **It disappeared.** Check `overlay.log` for a `Placement:` line. The reason shown there (e.g. `fullscreen app (ClassName)`) says why it hid itself.
- **"Calendar: offline".** It hasn't synced yet and can't reach Google (for example, Windows started it before Wi-Fi connected). It retries on its own when the network comes back; click it to try right away.
- **"Calendar: sign in required".** Your token was revoked or expired. Click the overlay to sign in again. If this keeps happening about once a week, Google is expiring the token. Google's docs don't say whether Personal mode tokens expire the way Testing-mode tokens do after 7 days.
- **Sign-in says the app isn't available to your account.** A Personal mode app only accepts the Google account that created the project. Sign in with that account, or share your calendars with it.
