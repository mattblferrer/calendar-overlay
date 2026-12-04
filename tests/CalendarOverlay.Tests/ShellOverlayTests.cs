using CalendarOverlay.Interop;

namespace CalendarOverlay.Tests;

public class ShellOverlayTests
{
    [Theory]
    [InlineData("XamlExplorerHostIslandWindow", null)]       // Alt-Tab, Task View (Windows 11)
    [InlineData("MultitaskingViewFrame", null)]
    [InlineData("TaskSwitcherWnd", null)]
    [InlineData("ForegroundStaging", null)]
    [InlineData("Windows.UI.Core.CoreWindow", "StartMenuExperienceHost")]
    [InlineData("Windows.UI.Core.CoreWindow", "SearchHost")]
    [InlineData("Windows.UI.Core.CoreWindow", "searchapp")]
    public void Shell_surfaces_are_not_fullscreen_apps(string cls, string? process) =>
        Assert.True(TaskbarTracker.IsShellOverlay(cls, process));

    [Theory]
    [InlineData("Windows.UI.Core.CoreWindow", "SomeUwpGame")]
    [InlineData("Windows.UI.Core.CoreWindow", null)]
    [InlineData("Chrome_WidgetWin_1", "chrome")]
    [InlineData("ApplicationFrameWindow", "ApplicationFrameHost")]
    public void Other_windows_can_still_count_as_fullscreen(string cls, string? process) =>
        Assert.False(TaskbarTracker.IsShellOverlay(cls, process));
}
