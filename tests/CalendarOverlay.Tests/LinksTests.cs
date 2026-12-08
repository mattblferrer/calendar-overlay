using CalendarOverlay.Core;

namespace CalendarOverlay.Tests;

public class LinksTests
{
    [Theory]
    [InlineData("https://meet.example.com/abc-defg-hij")]
    [InlineData("http://example.com/")]
    [InlineData("HTTPS://EXAMPLE.COM/x")]
    public void Web_links_are_accepted(string url)
    {
        Assert.True(Links.IsWeb(url, out var uri));
        Assert.NotNull(uri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("meet.example.com/abc")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("tel:+15555550100")]
    [InlineData("ms-settings:display")]
    public void Anything_else_is_refused(string? url)
    {
        Assert.False(Links.IsWeb(url, out var uri));
        Assert.Null(uri);
    }
}
