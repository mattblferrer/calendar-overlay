using CalendarOverlay.Startup;

namespace CalendarOverlay.Tests;

/// <summary>The daily update check's reading of GitHub's answer, and which builds offer to install themselves.</summary>
public class ReleaseTests
{
    private static readonly Version Current = new(1, 2, 0);
    private const string Page = "https://github.com/mattblferrer/calendar-overlay/releases/tag/";

    private static string Release(string tag, bool draft = false, bool prerelease = false, string? url = null) =>
        $$"""{ "tag_name": "{{tag}}", "html_url": "{{url ?? Page + tag}}", "draft": {{(draft ? "true" : "false")}}, "prerelease": {{(prerelease ? "true" : "false")}} }""";

    [Fact]
    public void Newer_release_is_an_update()
    {
        var update = Updates.Parse(Release("v1.3.0"), Current);
        Assert.NotNull(update);
        Assert.Equal(new Version(1, 3, 0), update.Version);
        Assert.Equal(Page + "v1.3.0", update.Url);
        Assert.NotNull(Updates.Parse(Release("v1.2.1"), Current));
        Assert.NotNull(Updates.Parse(Release("2.0.0"), Current)); // "v" is optional
    }

    [Theory]
    [InlineData("v1.2.0")] // same
    [InlineData("v1.1.9")] // older
    [InlineData("v1.2")] // same, written short
    [InlineData("latest")] // not a version
    public void Same_older_or_odd_tags_are_not_updates(string tag) =>
        Assert.Null(Updates.Parse(Release(tag), Current));

    [Fact]
    public void Drafts_prereleases_and_foreign_pages_are_ignored()
    {
        Assert.Null(Updates.Parse(Release("v9.0.0", draft: true), Current));
        Assert.Null(Updates.Parse(Release("v9.0.0", prerelease: true), Current));
        Assert.Null(Updates.Parse(Release("v9.0.0", url: "https://example.com/download"), Current));
        Assert.Null(Updates.Parse("""{ "message": "Not Found" }""", Current));
        Assert.Null(Updates.Parse("[]", Current));
    }

    [Fact]
    public void Update_checker_initializes()
    {
        // Runs the type initializer (all static fields). Their order once made it throw at the first real check.
        Assert.True(Updates.Current >= new Version(1, 0, 0));
    }

    [Theory]
    [InlineData(@"C:\src\calendar-overlay\src\CalendarOverlay\bin\Debug\net10.0-windows\CalendarOverlay.exe", true)]
    [InlineData(@"C:\src\calendar-overlay\src\CalendarOverlay\BIN\Release\net10.0-windows\win-x64\publish\CalendarOverlay.exe", true)]
    [InlineData(@"C:\Users\someone\Downloads\CalendarOverlay.exe", false)]
    [InlineData(@"C:\Users\someone\Downloads\binder\CalendarOverlay.exe", false)]
    public void Build_outputs_never_offer_to_install(string path, bool isBuild) =>
        Assert.Equal(isBuild, Installer.IsBuildOutput(path));
}
