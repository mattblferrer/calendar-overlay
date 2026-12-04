namespace CalendarOverlay.Core;

/// <summary>
/// The Google Calendar API still reports colors from Google's original ("classic") palette,
/// while the website shows the newer "modern" shades by default. This maps the classic values
/// to the shades the website shows, so the strip matches what the user sees there.
/// Custom colors (not in either palette) pass through unchanged.
/// </summary>
public static class GoogleColors
{
    private static readonly Dictionary<string, string> ClassicToModern = new(StringComparer.OrdinalIgnoreCase)
    {
        // Calendar palette (CalendarList colorId 1-24)
        ["#ac725e"] = "#795548", // Cocoa
        ["#d06b64"] = "#e67c73", // Flamingo
        ["#f83a22"] = "#d50000", // Tomato
        ["#fa573c"] = "#f4511e", // Tangerine
        ["#ff7537"] = "#ef6c00", // Pumpkin
        ["#ffad46"] = "#f09300", // Mango
        ["#42d692"] = "#009688", // Eucalyptus
        ["#16a765"] = "#0b8043", // Basil
        ["#7bd148"] = "#7cb342", // Pistachio
        ["#b3dc6c"] = "#c0ca33", // Avocado
        ["#fbe983"] = "#e4c441", // Citron
        ["#fad165"] = "#f6bf26", // Banana
        ["#92e1c0"] = "#33b679", // Sage
        ["#9fe1e7"] = "#039be5", // Peacock
        ["#9fc6e7"] = "#4285f4", // Cobalt
        ["#4986e7"] = "#3f51b5", // Blueberry
        ["#9a9cff"] = "#7986cb", // Lavender
        ["#b99aff"] = "#b39ddb", // Wisteria
        ["#c2c2c2"] = "#616161", // Graphite
        ["#cabdbf"] = "#a79b8e", // Birch
        ["#cca6ac"] = "#ad1457", // Radicchio
        ["#f691b2"] = "#d81b60", // Cherry Blossom
        ["#cd74e6"] = "#8e24aa", // Grape
        ["#a47ae2"] = "#9e69af", // Amethyst

        // Event palette (Event colorId 1-11)
        ["#a4bdfc"] = "#7986cb", // Lavender
        ["#7ae7bf"] = "#33b679", // Sage
        ["#dbadff"] = "#8e24aa", // Grape
        ["#ff887c"] = "#e67c73", // Flamingo
        ["#fbd75b"] = "#f6bf26", // Banana
        ["#ffb878"] = "#f4511e", // Tangerine
        ["#46d6db"] = "#039be5", // Peacock
        ["#e1e1e1"] = "#616161", // Graphite
        ["#5484ed"] = "#3f51b5", // Blueberry
        ["#51b749"] = "#0b8043", // Basil
        ["#dc2127"] = "#d50000", // Tomato
    };

    /// <summary>The website's shade for a classic palette color; anything else is returned as-is.</summary>
    public static string? ToWebsiteShade(string? hex) =>
        hex is not null && ClassicToModern.TryGetValue(hex.Trim(), out var modern) ? modern : hex;
}
