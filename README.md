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
- **Options (in Settings):** clock times instead of countdowns (`until 2:30 PM`, `at 3:00 PM`), `Free for 1h 10m` instead of the next event, a colored heads-up a few minutes before an event, and `No more events today` instead of tomorrow's first event. See [Settings](#settings).
- **Join button:** for a meeting with a Meet, Zoom or Teams link, a **Join** button appears on the overlay while it's on and from 10 minutes before it starts (change or turn off in Settings). Click it to open the meeting.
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
  - calendars you've hidden in Google Calendar or unchecked in Settings
  - invitations you haven't answered, if you set them to be hidden
  - whatever you filter out in Settings → Filters: events shown as free, Focus time, Out of office, or titles containing words you choose (`Lunch`, `Hold`). Hidden events don't count as what's on now.
- It fetches from Google every 5 minutes (change it in Settings) and right after waking from sleep. The countdown updates locally between fetches. If Google can't be reached, it keeps showing the last good data, dimmed.

## Install

1. Download `CalendarOverlay.exe` from the [latest release](https://github.com/mattblferrer/calendar-overlay/releases/latest). It's one file and doesn't need .NET installed.
2. Run it. It offers to install itself in `%LOCALAPPDATA%\Programs\CalendarOverlay` (no administrator rights needed). Choose **No** to run it from where it is instead.
3. The setup guide opens and walks you through connecting your Google Calendar: your own free Google Cloud project, its client file, and signing in (see [step 2 below](#2-create-your-own-google-oauth-client-one-time) for what it involves).

It turns on **Start with Windows** after you sign in. Once a day it checks GitHub for a newer release; when there is one, the right-click menu and **Settings → About** say so. Download the new exe and run it: it replaces the installed copy (closing it first) and keeps your settings and sign-in.

Windows SmartScreen may warn about an unrecognized app the first time, because the exe isn't code-signed. Choose **More info → Run anyway**.

## Build from source

### 1. Install the .NET 10 SDK

```
winget install Microsoft.DotNet.SDK.10
```

### 2. Create your own Google OAuth client (one time)

The app walks you through this itself: when it starts with no `credentials.json`, it opens a **setup guide** with these same steps, links to each Google Cloud page, a button that copies the client file you downloaded into place (and catches a Web client or service account key picked by mistake), and a **Sign in with Google** button. You can open it again from **Settings → Account**, for example to set up a new project for another account; choosing a different client file signs you out of the old one. The steps below are the same thing by hand.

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

The first run opens the setup guide; its **Sign in with Google** button opens your browser. The app never opens the browser on its own. If you close the browser tab before finishing, the button turns into **Restart sign-in**. After that, the token is stored in `%LOCALAPPDATA%\CalendarOverlay\token\` and is refreshed silently.

### 4. Install (start with Windows)

Run these in **PowerShell** (the default in Windows Terminal), from the repo root:

```powershell
Get-Process CalendarOverlay -ErrorAction SilentlyContinue | Stop-Process   # close any running copy first
dotnet publish src/CalendarOverlay -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "$env:LOCALAPPDATA\Programs\CalendarOverlay"
& "$env:LOCALAPPDATA\Programs\CalendarOverlay\CalendarOverlay.exe"
```

> Use `$env:LOCALAPPDATA`, not `%LOCALAPPDATA%`. PowerShell doesn't expand `%...%`, so `dotnet publish` would create a folder literally named `%LOCALAPPDATA%` inside the repo.

The installed copy turns on **Start with Windows** after its first successful sign-in. You can turn it off from the right-click menu or **Settings**. If it was turned on from a `dotnet run` build, the installed copy points it back at itself the next time it starts.

### Releases

Push a version tag to publish one:

```powershell
git tag v1.2.3
git push origin v1.2.3
```

The [release workflow](.github/workflows/release.yml) runs the tests, publishes a single self-contained `CalendarOverlay.exe` (no .NET install needed, about 60 MB) with that version, and attaches it to a new GitHub Release with generated notes. Tags must look like `vMAJOR.MINOR.PATCH`. Between releases, the project file's `<Version>` is what local builds report.

### Continuous integration

Every push, every pull request into `main`, and a manual **Run workflow** trigger the [CI workflow](.github/workflows/ci.yml) on a Windows runner. It builds the solution in Release, runs the tests, and publishes the exe with the same flags as the install command above. The run page shows a test summary and a code coverage summary.

Each run keeps two artifacts:

- **`CalendarOverlay-win-x64`**: the published `CalendarOverlay.exe`. To use it instead of building locally, extract it into `%LOCALAPPDATA%\Programs\CalendarOverlay\`. It needs the .NET 10 Desktop Runtime and your own `credentials.json`, the same as a local build.
- **`test-results`**: the `.trx` test results, the raw coverage file and an HTML coverage report.

## Using it

| Action | Result |
| --- | --- |
| Hover | Tooltip with full title, time range, calendar, location, overlapping events, last sync time |
| Click | Shows a flyout with what's on now and the next 5 events (change the number in **Settings**), with their locations; click one to open it in Google Calendar. Clicking **Join** opens the meeting instead. If it says `setup needed`, clicking opens the setup guide; if it asks you to sign in, clicking signs in. Click outside or press Esc to close. |
| Shift + drag | Moves it left/right; the offset is remembered |
| Right-click | Update available (when there is one) · Refresh now · Open Google Calendar · Show event time · Start with Windows · Reset position · Settings · Sign out · Exit |

It hides itself while a fullscreen app (video, game, presentation) is in front (unless you turn that off in Settings), and while an auto-hidden taskbar is tucked away. Start, Search, Alt-Tab and Task View don't hide it.

### Settings

Right-click → **Settings**. It has a page per section, picked from the sidebar on the left. Changes apply and save right away.

| Page | Setting | Default |
| --- | --- | --- |
| Taskbar | **Time format:** countdown (`25m left`, `in 1h 10m`) or clock time (`until 2:30 PM`, `at 3:00 PM`) | Countdown |
| | **Show free time:** when nothing is on, `Free for 1h 10m` instead of the next event (hover to see it) | Off |
| | **Heads-up before an event:** tints the overlay in the event's color 1 to 30 minutes before it starts | Off |
| | **Join button:** off, or from 5, 10 or 15 minutes before a meeting with a video link starts until it ends | 10 minutes |
| | **How far ahead to look:** any time, the next 24 hours, or today only. Later events show `No more events today` / `Nothing in the next 24 hours`; the flyout still lists them | Any time |
| | **Show event time:** second row with the time range (also in the right-click menu) | Off |
| | **Count overlapping events:** the `+N` | On |
| | **Hide during fullscreen apps** | On |
| Appearance | **Theme:** match Windows (the taskbar's theme), light or dark, for the overlay, menu and flyout | Match Windows |
| | **Text size:** 10 to 16 | 12 |
| | **Longest title:** titles past this width end in `…` | 220 |
| | **Distance from the tray** (same as Shift+drag), with **Reset** | 0 |
| Flyout | **Upcoming events shown:** 1 to 10; events in progress are always listed too | 5 |
| | **Clicking an event:** opens it in Google Calendar, or joins the meeting (Meet, or a Zoom/Teams link added through Google Calendar) when there is one | Google Calendar |
| Calendars | **Check for changes:** every 1 to 60 minutes | 5 minutes |
| | **Include calendars unchecked in Google Calendar:** lets you pick those too | Off |
| | **Calendars to show:** a checkbox per calendar | Those checked in Google Calendar |
| Filters | **Invitations you haven't answered:** show, show dimmed, or hide | Show |
| | **Hide events shown as free** ("Show as: Free" in Google Calendar) | Off |
| | **Hide focus time** / **Hide out of office** (Google Calendar's own block types) | Off |
| | **Hide events whose title contains:** words or phrases separated by commas, any case | None |
| General | **Start with Windows** (also in the right-click menu) | On, for the installed copy |
| Account | Which Google account is signed in; **Sign in** / **Sign out**; **Open setup guide** | |
| About | Version; **Open data folder**, **Open log**; **Download** when a newer release is out | |
| | **Check for updates:** once a day, asks GitHub for the latest release (nothing about you is sent) | On |

The calendar list comes from the last sync, so it's there offline too. Changing it syncs again right away.

## Files

Everything lives in `%LOCALAPPDATA%\CalendarOverlay\`, and none of it is in the repo:

| File | Purpose |
| --- | --- |
| `credentials.json` | Your OAuth client (you provide this) |
| `token\` | Your Google refresh token. Delete it or use **Sign out** to sign out |
| `settings.json` | Everything the Settings window sets (see below) |
| `cache.json` | Last successful fetch, plus your calendar list and account email for the Settings window |
| `overlay.log` | Diagnostics (placement changes, fetch errors) |

### `settings.json`

```json
{
  "RefreshMinutes": 5,
  "ExcludedCalendarIds": ["en.usa#holiday@group.v.calendar.google.com"],
  "IncludeHiddenCalendars": false,
  "OffsetDip": 0,
  "MaxTitleWidthDip": 220,
  "FontSize": 12,
  "Theme": "System",
  "ShowOverlapCount": true,
  "ShowEventTime": false,
  "TimeStyle": "Countdown",
  "ShowFreeTime": false,
  "HeadsUpMinutes": 0,
  "LookAhead": "Any",
  "UnansweredEvents": "Show",
  "EventClickAction": "OpenInCalendar",
  "JoinButtonMinutes": 10,
  "HideShownAsFree": false,
  "HideFocusTime": false,
  "HideOutOfOffice": false,
  "HiddenKeywords": ["Lunch", "Hold"],
  "HideInFullscreen": true,
  "CheckForUpdates": true,
  "UpcomingEventCount": 5
}
```

The Settings window covers all of these. If you edit the file by hand, restart the app afterwards. Numbers outside the ranges the Settings window offers are pulled into range, and an unknown name (`"LookAhead": "Tomorrow"`) reads as that setting's default. Other values: `TimeStyle` `Countdown`/`Clock`, `LookAhead` `Any`/`Next24Hours`/`Today`, `UnansweredEvents` `Show`/`Dim`/`Hide`, `EventClickAction` `OpenInCalendar`/`JoinMeeting`, `Theme` `System`/`Light`/`Dark`.

## Project layout

```
CalendarOverlay.slnx                solution (src + tests)
.claude/
  CLAUDE.md                         guidance for working on the code: architecture, behavior rules, workflow
.github/workflows/
  ci.yml                            GitHub Actions: build, test, coverage, publish on every push
  release.yml                       on a vX.Y.Z tag: test, publish a self-contained exe, create the GitHub Release
docs/
  code_review.md                    log of code reviews and their findings
src/CalendarOverlay/
  App.xaml.cs                       single instance, startup
  OverlayController.cs              fetch schedule, status, rendering, tooltip, left-click flyout
  OverlayWindow.xaml(.cs)           the window: placement, z-order, theme, mouse, right-click menu
  AgendaWindow.xaml(.cs)            left-click flyout: what's on now and the next few events
  SettingsWindow.xaml(.cs)          Settings window (right-click → Settings); ISettingsHost
  SetupWindow.xaml(.cs)             first-run setup guide: Google Cloud project, client file, sign-in
  WindowStyles.xaml                 card and sidebar styles shared by the Settings and Setup windows
  MenuStyles.xaml                   Windows 11 styling for the right-click menu
  Ui.cs                             shared WPF helpers: colors, flyout palette, opening links, single-instance windows
  Interop/TaskbarTracker.cs         finds Shell_TrayWnd / TrayNotifyWnd; auto-hide and fullscreen detection
  Interop/NativeMethods.cs          P/Invoke
  Calendar/GoogleCalendarSource.cs  OAuth, fetching, filtering, event colors
  Calendar/EventCache.cs            offline cache (events, calendar list, account)
  Calendar/CalendarInfo.cs          a calendar as the Settings window lists it
  Calendar/CredentialsFile.cs       checks and saves the client file picked in the setup guide
  Core/EventSelector.cs             pure Now/Next selection
  Core/DisplayFormatter.cs          pure text formatting
  Core/OverlayView.cs               pure: applies the display settings (free time, heads-up, Join, look-ahead, unanswered)
  Core/EventFilter.cs               pure: events hidden by Settings → Filters (shown as free, block types, keywords)
  Core/DisplayOptions.cs            the display settings and their enums
  Core/Agenda.cs                    pure flyout rows (now + next N)
  Core/GoogleColors.cs              maps Google's API colors to the shades the website shows
  Core/Links.cs                     pure: which links the app will open (http/https only)
  Settings/                         settings.json, data paths, log
  Startup/AutoStart.cs              Start with Windows (HKCU Run key)
  Startup/Installer.cs              a downloaded exe installs itself (or replaces an older installed copy)
  Startup/Updates.cs                daily check of GitHub's latest release
  Assets/CalendarOverlay.ico        app icon (exe, Settings window)
tools/make_icon.py                  draws the app icon (Python + Pillow); rerun after changing it
tests/CalendarOverlay.Tests/        xUnit tests for selection, formatting, filtering, colors, flyout rows, tooltip, client file check
```

## Troubleshooting

- **Installing says the running copy didn't close.** Copies from before the self-installer can't be asked to close. Right-click the overlay → **Exit**, then run the new exe again.
- **"Calendar: setup needed".** There's no `credentials.json` yet. Click the overlay to open the setup guide.
- **Overlay is in the wrong spot.** Shift+drag it, or check `overlay.log`. If it says `TrayNotifyWnd unusable; using fallback offset`, this Windows build doesn't expose the tray window, and the overlay falls back to a fixed offset from the right edge.
- **It disappeared.** Check `overlay.log` for a `Placement:` line. The reason shown there (e.g. `fullscreen app (ClassName)`) says why it hid itself.
- **"Calendar: offline".** It hasn't synced yet and can't reach Google (for example, Windows started it before Wi-Fi connected). It retries on its own when the network comes back; click it to try right away.
- **"Calendar: sign in required".** Your token was revoked or expired. Click the overlay to sign in again. If this keeps happening about once a week, Google is expiring the token. Google's docs don't say whether Personal mode tokens expire the way Testing-mode tokens do after 7 days.
- **Sign-in says the app isn't available to your account.** A Personal mode app only accepts the Google account that created the project. Sign in with that account, or share your calendars with it.
