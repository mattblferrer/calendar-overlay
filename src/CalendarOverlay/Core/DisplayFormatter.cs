using System.Globalization;
using CalendarOverlay.Calendar;

namespace CalendarOverlay.Core;

/// <summary>
/// The overlay text split into parts so the UI can ellipsize only the title
/// and always keep the countdown visible. <see cref="Time"/> is an optional second row
/// (the event's time range); empty means a single row.
/// </summary>
public sealed record DisplayText(string Label, string Title, string Detail, string Time = "")
{
    public override string ToString()
    {
        var parts = new List<string>();
        var head = string.IsNullOrEmpty(Title) ? Label : $"{Label} {Title}";
        if (!string.IsNullOrEmpty(head)) parts.Add(head);
        if (!string.IsNullOrEmpty(Detail)) parts.Add(Detail);
        var row1 = string.Join(DisplayFormatter.Separator, parts);
        return string.IsNullOrEmpty(Time) ? row1 : $"{row1}\n{Time}";
    }
}

public static class DisplayFormatter
{
    public const string Separator = " · ";
    public const string UntitledEvent = "(No title)";
    public static readonly TimeSpan RelativeLimit = TimeSpan.FromHours(24);

    public static DisplayText Format(
        Selection selection,
        DateTimeOffset now,
        TimeZoneInfo timeZone,
        CultureInfo culture,
        bool showOverlapCount = true,
        bool showTime = false,
        TimeStyle timeStyle = TimeStyle.Countdown)
    {
        string TimeRow(CalendarEvent e) => showTime ? FormatTimeRange(e, now, timeZone, culture) : "";

        switch (selection)
        {
            case CurrentSelection c:
                var detail = timeStyle == TimeStyle.Clock
                    ? $"until {ClockTime(c.Event.End, now, timeZone, culture)}"
                    : $"{FormatDuration(c.Event.End - now)} left";
                if (showOverlapCount && c.Overlapping.Count > 0)
                    detail += $" +{c.Overlapping.Count}";
                return new DisplayText("Now:", CleanTitle(c.Event.Title), detail, TimeRow(c.Event));

            case NextSelection n:
                var until = n.Event.Start - now;
                string when;
                if (until < RelativeLimit)
                {
                    when = timeStyle == TimeStyle.Clock
                        ? $"at {ClockTime(n.Event.Start, now, timeZone, culture)}"
                        : $"in {FormatDuration(until)}";
                }
                else
                {
                    var local = TimeZoneInfo.ConvertTime(n.Event.Start, timeZone);
                    when = local.ToString("ddd ", culture) + local.ToString("t", culture);
                }
                return new DisplayText("Next:", CleanTitle(n.Event.Title), when, TimeRow(n.Event));

            default:
                return new DisplayText("No upcoming events", "", "");
        }
    }

    /// <summary>
    /// Nothing in progress: "Free for 1h 10m" (countdown) or "Free until 3:00 PM" (clock). Past 24 hours both
    /// read "Free until Mon 9:00 AM", like the Next countdown.
    /// </summary>
    public static DisplayText FormatFreeTime(DateTimeOffset nextStart, DateTimeOffset now, TimeZoneInfo timeZone, CultureInfo culture, TimeStyle timeStyle)
    {
        var until = nextStart - now;
        if (until < RelativeLimit && timeStyle == TimeStyle.Countdown)
            return new DisplayText("Free", $"for {FormatDuration(until)}", "");
        var local = TimeZoneInfo.ConvertTime(nextStart, timeZone);
        var at = until < RelativeLimit ? ClockTime(nextStart, now, timeZone, culture) : local.ToString("ddd ", culture) + local.ToString("t", culture);
        return new DisplayText("Free", $"until {at}", "");
    }

    /// <summary>"2:30 PM" today, "Sat 2:30 PM" on another day (local time zone).</summary>
    public static string ClockTime(DateTimeOffset t, DateTimeOffset now, TimeZoneInfo timeZone, CultureInfo culture)
    {
        var local = TimeZoneInfo.ConvertTime(t, timeZone);
        var today = TimeZoneInfo.ConvertTime(now, timeZone).Date;
        return (local.Date == today ? "" : local.ToString("ddd ", culture)) + local.ToString("t", culture);
    }

    /// <summary>
    /// "7:30 PM to 8:00 PM" in the local time zone. The start gets a weekday when it isn't today,
    /// and the end gets one when it falls on a different day than the start.
    /// </summary>
    public static string FormatTimeRange(CalendarEvent e, DateTimeOffset now, TimeZoneInfo timeZone, CultureInfo culture)
    {
        var start = TimeZoneInfo.ConvertTime(e.Start, timeZone);
        var end = TimeZoneInfo.ConvertTime(e.End, timeZone);
        var today = TimeZoneInfo.ConvertTime(now, timeZone).Date;

        string At(DateTimeOffset t, bool withDay) =>
            (withDay ? t.ToString("ddd ", culture) : "") + t.ToString("t", culture);

        return $"{At(start, start.Date != today)} to {At(end, end.Date != start.Date)}";
    }

    /// <summary>
    /// Under a minute shows "&lt;1m". Otherwise minutes are rounded up, so a countdown
    /// never reads "in 0m" before an event starts or "0m left" while it's still on.
    /// </summary>
    public static string FormatDuration(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1))
            return "<1m";

        var totalMinutes = (long)Math.Ceiling(span.TotalMinutes);
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;

        if (hours == 0) return $"{minutes}m";
        if (minutes == 0) return $"{hours}h";
        return $"{hours}h {minutes}m";
    }

    public static string CleanTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return UntitledEvent;
        // Collapse newlines/tabs and runs of whitespace into single spaces.
        return string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
