using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using CalendarOverlay.Settings;

namespace CalendarOverlay.Startup;

/// <summary>A newer release on GitHub, and its release page.</summary>
internal sealed record AvailableUpdate(Version Version, string Url);

/// <summary>
/// Checks the project's GitHub releases for a newer version (Settings → About, on by default). The request is
/// anonymous and carries nothing about the user: just the app name and version, as GitHub's API requires.
/// </summary>
internal static class Updates
{
    private const string LatestReleaseApi = "https://api.github.com/repos/mattblferrer/calendar-overlay/releases/latest";
    private const string ReleasePagePrefix = "https://github.com/mattblferrer/calendar-overlay/releases/";

    /// <summary>This build's version (major.minor.patch). Declared before Http, which uses it.</summary>
    public static Version Current { get; } = Trim(typeof(Updates).Assembly.GetName().Version ?? new Version(0, 0, 0));

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CalendarOverlay", Current.ToString(3)));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    /// <summary>The latest release if it's newer than this build; null if not, or if GitHub can't be reached.</summary>
    public static async Task<AvailableUpdate?> CheckAsync(CancellationToken ct)
    {
        try
        {
            var json = await Http.GetStringAsync(LatestReleaseApi, ct);
            return Parse(json, Current);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            Log.Write("Update check: no releases published yet");
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            Log.Write($"Update check failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Reads GitHub's "latest release" answer. Only a published (not draft or pre-release) release tagged vX.Y.Z,
    /// newer than <paramref name="current"/>, with a release page on this project counts.
    /// </summary>
    internal static AvailableUpdate? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;
        if (!root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String) return null;
        if (!root.TryGetProperty("html_url", out var url) || url.ValueKind != JsonValueKind.String) return null;

        var tagText = tag.GetString()!.TrimStart('v', 'V');
        if (!Version.TryParse(tagText, out var version)) return null;
        var page = url.GetString()!;
        if (!page.StartsWith(ReleasePagePrefix, StringComparison.Ordinal)) return null;

        return Trim(version) > Trim(current) ? new AvailableUpdate(Trim(version), page) : null;
    }

    private static bool Bool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
}
