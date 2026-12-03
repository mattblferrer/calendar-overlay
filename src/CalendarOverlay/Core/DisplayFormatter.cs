using System.Globalization;

namespace CalendarOverlay.Core;

/// <summary>
/// The overlay text split into parts so the UI can ellipsize only the title
/// and always keep the countdown visible.
/// </summary>
public sealed record DisplayText(string Label, string Title, string Detail)
{
    public override string ToString()
    {
        var parts = new List<string>();
        var head = string.IsNullOrEmpty(Title) ? Label : $"{Label} {Title}";
        if (!string.IsNullOrEmpty(head)) parts.Add(head);
        if (!string.IsNullOrEmpty(Detail)) parts.Add(Detail);
        return string.Join(DisplayFormatter.Separator, parts);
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
        bool showOverlapCount = true)
    {
        switch (selection)
        {
            case CurrentSelection c:
                var detail = $"{FormatDuration(c.Event.End - now)} left";
                if (showOverlapCount && c.Overlapping.Count > 0)
                    detail += $" +{c.Overlapping.Count}";
                return new DisplayText("Now:", CleanTitle(c.Event.Title), detail);

            case NextSelection n:
                var until = n.Event.Start - now;
                string when;
                if (until < RelativeLimit)
                {
                    when = $"in {FormatDuration(until)}";
                }
                else
                {
                    var local = TimeZoneInfo.ConvertTime(n.Event.Start, timeZone);
                    when = local.ToString("ddd ", culture) + local.ToString("t", culture);
                }
                return new DisplayText("Next:", CleanTitle(n.Event.Title), when);

            default:
                return new DisplayText("No upcoming events", "", "");
        }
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
