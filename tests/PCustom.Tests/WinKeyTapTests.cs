using PCustom.Core.Dock;

namespace PCustom.Tests;

public class WinKeyTapTests
{
    private const int E = 0x45;

    [Fact]
    public void Tap_alone_is_masked()
    {
        var t = new WinKeyTap();
        Assert.Equal(WinKeyAction.Pass, t.OnKey(WinKeyTap.VkLWin, true, false));
        Assert.Equal(WinKeyAction.MaskAndShow, t.OnKey(WinKeyTap.VkLWin, false, false));
    }

    [Fact]
    public void Held_win_auto_repeat_is_still_a_tap()
    {
        var t = new WinKeyTap();
        t.OnKey(WinKeyTap.VkRWin, true, false);
        t.OnKey(WinKeyTap.VkRWin, true, false);
        Assert.Equal(WinKeyAction.MaskAndShow, t.OnKey(WinKeyTap.VkRWin, false, false));
    }

    [Fact]
    public void Chord_is_passed_through()
    {
        var t = new WinKeyTap();
        t.OnKey(WinKeyTap.VkLWin, true, false);
        t.OnKey(E, true, false);
        t.OnKey(E, false, false);
        Assert.Equal(WinKeyAction.Pass, t.OnKey(WinKeyTap.VkLWin, false, false));
    }

    [Fact]
    public void Injected_events_are_ignored()
    {
        var t = new WinKeyTap();
        t.OnKey(WinKeyTap.VkLWin, true, false);
        t.OnKey(WinKeyTap.VkMask, true, true);
        t.OnKey(WinKeyTap.VkMask, false, true);
        Assert.Equal(WinKeyAction.MaskAndShow, t.OnKey(WinKeyTap.VkLWin, false, false));
        Assert.Equal(WinKeyAction.Pass, t.OnKey(WinKeyTap.VkLWin, false, true));
    }

    [Fact]
    public void Chord_state_resets_for_the_next_press()
    {
        var t = new WinKeyTap();
        t.OnKey(WinKeyTap.VkLWin, true, false);
        t.OnKey(E, true, false);
        t.OnKey(WinKeyTap.VkLWin, false, false);
        t.OnKey(WinKeyTap.VkLWin, true, false);
        Assert.Equal(WinKeyAction.MaskAndShow, t.OnKey(WinKeyTap.VkLWin, false, false));
    }

    [Fact]
    public void Win_release_without_press_does_nothing() =>
        Assert.Equal(WinKeyAction.Pass, new WinKeyTap().OnKey(WinKeyTap.VkLWin, false, false));

    [Fact]
    public void Keys_without_win_pass() =>
        Assert.Equal(WinKeyAction.Pass, new WinKeyTap().OnKey(E, true, false));
}
