using PCustom.Core.Shell;

namespace PCustom.Tests;

public class FullscreenPolicyTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect FullMonitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect Maximized = new(0, 0, 1920, 1048); // taskbar still visible
    private const int Busy = 2, D3D = 3, Presentation = 4, AcceptsNotifications = 5;

    private static ForegroundInfo Fg(string cls, PixelRect bounds, bool own = false, bool visible = true,
        bool minimized = false) => new(cls, own, visible, minimized, bounds);

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    [InlineData("Shell_TrayWnd")]
    [InlineData("Shell_SecondaryTrayWnd")]
    public void Desktop_or_taskbar_in_foreground_never_hides(string cls)
    {
        Assert.False(FullscreenPolicy.ShouldHide(Fg(cls, FullMonitor), Monitor, Busy));
        Assert.False(FullscreenPolicy.ShouldHide(Fg(cls, FullMonitor), Monitor, D3D));
        Assert.False(FullscreenPolicy.ShouldHide(Fg(cls, FullMonitor), Monitor, Presentation));
    }

    [Fact]
    public void Window_covering_the_monitor_hides()
    {
        Assert.True(FullscreenPolicy.ShouldHide(Fg("Chrome_WidgetWin_1", FullMonitor), Monitor, AcceptsNotifications));
        // Larger than the monitor (e.g. without DWM frame bounds) still covers it.
        Assert.True(FullscreenPolicy.ShouldHide(Fg("X", new(-8, -8, 1928, 1088)), Monitor, AcceptsNotifications));
    }

    [Fact]
    public void Maximized_window_with_taskbar_visible_does_not_hide() =>
        Assert.False(FullscreenPolicy.ShouldHide(Fg("Chrome_WidgetWin_1", Maximized), Monitor, AcceptsNotifications));

    [Fact]
    public void Busy_state_alone_does_not_hide() =>
        Assert.False(FullscreenPolicy.ShouldHide(Fg("Chrome_WidgetWin_1", Maximized), Monitor, Busy));

    [Fact]
    public void Fullscreen_window_on_another_monitor_does_not_hide() =>
        Assert.False(FullscreenPolicy.ShouldHide(Fg("X", new(1920, 0, 3840, 1080)), Monitor, AcceptsNotifications));

    [Fact]
    public void Minimized_or_invisible_window_does_not_hide()
    {
        Assert.False(FullscreenPolicy.ShouldHide(Fg("X", FullMonitor, minimized: true), Monitor, AcceptsNotifications));
        Assert.False(FullscreenPolicy.ShouldHide(Fg("X", FullMonitor, visible: false), Monitor, AcceptsNotifications));
    }

    [Fact]
    public void Own_window_does_not_hide() =>
        Assert.False(FullscreenPolicy.ShouldHide(Fg("HwndWrapper", FullMonitor, own: true), Monitor, Presentation));

    [Fact]
    public void Exclusive_d3d_or_presentation_mode_hides_with_an_ordinary_foreground()
    {
        Assert.True(FullscreenPolicy.ShouldHide(Fg("Game", Maximized), Monitor, D3D));
        Assert.True(FullscreenPolicy.ShouldHide(Fg("PowerPoint", Maximized), Monitor, Presentation));
        Assert.True(FullscreenPolicy.ShouldHide(null, Monitor, D3D));
        Assert.False(FullscreenPolicy.ShouldHide(null, Monitor, Busy));
    }
}
