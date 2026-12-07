using System.Text.Json;
using CalendarOverlay.Settings;

namespace CalendarOverlay.Calendar;

/// <summary>
/// The user's own OAuth client file. The setup guide copies the file they downloaded from their Google Cloud
/// project to %LOCALAPPDATA%\CalendarOverlay\credentials.json, the only place the app reads it from.
/// </summary>
internal static class CredentialsFile
{
    private const long MaxBytes = 64 * 1024; // a client file is well under 1 KB

    /// <summary>Null if <paramref name="json"/> is a Desktop app client; otherwise what's wrong, worded for the user.</summary>
    internal static string? Problem(string json)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(json);
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return "That file isn't a Google client file. Download the JSON from the client you created.";
        }
        if (root.ValueKind != JsonValueKind.Object)
            return "That file isn't a Google client file. Download the JSON from the client you created.";

        if (root.TryGetProperty("installed", out var installed) && installed.ValueKind == JsonValueKind.Object)
        {
            return HasText(installed, "client_id") && HasText(installed, "client_secret")
                ? null
                : "That file is missing the client ID or secret. Download it again from Google Cloud.";
        }
        if (root.TryGetProperty("web", out _))
            return "That's a Web application client. Create a client with the Desktop app type instead.";
        if (root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "service_account")
            return "That's a service account key. Create an OAuth client with the Desktop app type instead.";
        return "That file isn't a Google client file. Download the JSON from the client you created.";
    }

    private static bool HasText(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString());

    /// <summary>The client ID of a Desktop app client file, or null if it isn't one.</summary>
    internal static string? ClientId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("installed", out var installed)
                && installed.ValueKind == JsonValueKind.Object
                && installed.TryGetProperty("client_id", out var id)
                && id.ValueKind == JsonValueKind.String
                ? id.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Checks the downloaded file and copies it into place, replacing any earlier one. Returns null on success,
    /// otherwise what went wrong. <paramref name="newClient"/> is set when it replaced a different client (so a
    /// sign-in made with the old one no longer fits). The file's contents are never logged.
    /// </summary>
    public static string? Import(string sourcePath, out bool newClient)
    {
        newClient = false;
        try
        {
            var info = new FileInfo(sourcePath);
            if (!info.Exists) return "That file doesn't exist anymore.";
            if (info.Length > MaxBytes) return "That file is too big to be a Google client file.";

            var json = File.ReadAllText(sourcePath);
            if (Problem(json) is { } problem) return problem;

            var oldId = File.Exists(AppPaths.CredentialsFile) ? ClientId(File.ReadAllText(AppPaths.CredentialsFile)) : null;
            newClient = oldId != ClientId(json);

            AppPaths.EnsureDataDir();
            var tmp = AppPaths.CredentialsFile + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, AppPaths.CredentialsFile, overwrite: true);
            Log.Write("Client file saved by the setup guide");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            newClient = false; // nothing was replaced
            Log.Write($"Couldn't save the client file: {ex.Message}");
            return $"Couldn't save the file: {ex.Message}";
        }
    }
}
