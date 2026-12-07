namespace CalendarOverlay.Core;

/// <summary>How times read on the taskbar: "25m left" / "in 1h 10m", or "until 2:30 PM" / "at 3:00 PM".</summary>
public enum TimeStyle { Countdown, Clock }

/// <summary>How far ahead the taskbar looks for the next event. Later events show an empty state instead.</summary>
public enum LookAhead { Any, Next24Hours, Today }

/// <summary>Invitations the user hasn't answered (their own attendee status is "needsAction").</summary>
public enum UnansweredEvents { Show, Dim, Hide }

/// <summary>What clicking an event in the flyout opens.</summary>
public enum EventClickAction { OpenInCalendar, JoinMeeting }

/// <summary>Colors for the overlay, its menu and the flyout. System follows the Windows (taskbar) theme.</summary>
public enum OverlayTheme { System, Light, Dark }

/// <summary>The display settings that decide the overlay text. Defaults match the app's defaults.</summary>
public sealed record DisplayOptions(
    bool ShowOverlapCount = true,
    bool ShowTime = false,
    TimeStyle TimeStyle = TimeStyle.Countdown,
    bool ShowFreeTime = false,
    int HeadsUpMinutes = 0,
    LookAhead LookAhead = LookAhead.Any,
    UnansweredEvents Unanswered = UnansweredEvents.Show);
