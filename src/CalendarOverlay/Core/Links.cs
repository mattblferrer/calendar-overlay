using System.Diagnostics.CodeAnalysis;

namespace CalendarOverlay.Core;

public static class Links
{
    /// <summary>An absolute http or https URL: the only kind the app opens or offers to join.</summary>
    public static bool IsWeb([NotNullWhen(true)] string? url, [NotNullWhen(true)] out Uri? uri)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            return true;
        uri = null;
        return false;
    }
}
