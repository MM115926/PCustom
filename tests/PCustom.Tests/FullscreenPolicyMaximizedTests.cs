using PCustom.Core.Shell;

namespace PCustom.Tests;

/// <summary>With the native taskbar auto-hidden, ordinary maximized windows cover the whole monitor.</summary>
public class FullscreenPolicyMaximizedTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect MaximizedFrame = new(0, 0, 1920, 1080);
    private const int AcceptsNotifications = 5, D3D = 3;

    [Fact]
    public void Maximized_window_covering_the_monitor_does_not_hide()
    {
        var fg = new ForegroundInfo("Chrome_WidgetWin_1", false, true, false, MaximizedFrame)
        {
            IsMaximized = true,
            HasCaption = true,
        };
        Assert.False(FullscreenPolicy.ShouldHide(fg, Monitor, AcceptsNotifications));
    }

    [Fact]
    public void Maximized_window_without_caption_does_not_hide()
    {
        var fg = new ForegroundInfo("Frameless", false, true, false, MaximizedFrame) { IsMaximized = true };
        Assert.False(FullscreenPolicy.ShouldHide(fg, Monitor, AcceptsNotifications));
    }

    [Fact]
    public void Captioned_window_sized_to_the_monitor_does_not_hide()
    {
        var fg = new ForegroundInfo("Notepad", false, true, false, MaximizedFrame) { HasCaption = true };
        Assert.False(FullscreenPolicy.ShouldHide(fg, Monitor, AcceptsNotifications));
    }

    [Fact]
    public void Borderless_fullscreen_window_still_hides()
    {
        var fg = new ForegroundInfo("Chrome_WidgetWin_1", false, true, false, MaximizedFrame);
        Assert.True(FullscreenPolicy.ShouldHide(fg, Monitor, AcceptsNotifications));
    }

    [Fact]
    public void Exclusive_fullscreen_hides_even_when_reported_maximized()
    {
        var fg = new ForegroundInfo("Game", false, true, false, MaximizedFrame) { IsMaximized = true, HasCaption = true };
        Assert.True(FullscreenPolicy.ShouldHide(fg, Monitor, D3D));
    }
}
