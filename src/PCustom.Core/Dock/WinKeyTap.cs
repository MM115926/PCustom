namespace PCustom.Core.Dock;

/// <summary>What the keyboard hook does with one key event.</summary>
public enum WinKeyAction
{
    /// <summary>Pass the event on unchanged.</summary>
    Pass,

    /// <summary>
    /// A Windows key released with no other key pressed since it went down (a "tap", which opens
    /// Start). The hook sends a neutral mask key first, so Windows sees a chord and skips Start,
    /// then passes the release on and shows the dock.
    /// </summary>
    MaskAndShow,
}

/// <summary>
/// Tells a Windows-key tap from a chord (Win+E, Win+L, Win+Shift+S...). Feed it every physical
/// (non-injected) key event; injected events, including the mask key itself, are ignored.
/// </summary>
public sealed class WinKeyTap
{
    public const int VkLWin = 0x5B;
    public const int VkRWin = 0x5C;

    /// <summary>Unassigned virtual key used as the mask (AutoHotkey's default, vkE8).</summary>
    public const int VkMask = 0xE8;

    private bool _winDown;
    private bool _chord;

    public WinKeyAction OnKey(int vk, bool down, bool injected)
    {
        if (injected) return WinKeyAction.Pass;
        var isWin = vk is VkLWin or VkRWin;
        if (down)
        {
            if (isWin)
            {
                // Auto-repeat of a held Win key, or the other Win key: keep the chord state.
                if (!_winDown) _chord = false;
                _winDown = true;
            }
            else if (_winDown)
            {
                _chord = true;
            }
            return WinKeyAction.Pass;
        }

        if (!isWin) return WinKeyAction.Pass;
        var tap = _winDown && !_chord;
        _winDown = false;
        _chord = false;
        return tap ? WinKeyAction.MaskAndShow : WinKeyAction.Pass;
    }
}
