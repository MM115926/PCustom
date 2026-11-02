namespace PCustom.Core.Shell;

/// <summary>The foreground window as seen when deciding whether to hide for a fullscreen app.</summary>
public readonly record struct ForegroundInfo(
    string ClassName, bool IsOwnWindow, bool IsVisible, bool IsMinimized, PixelRect Bounds)
{
    /// <summary>The window is maximized (IsZoomed / WS_MAXIMIZE).</summary>
    public bool IsMaximized { get; init; }

    /// <summary>The window style includes a full caption (WS_CAPTION = WS_BORDER | WS_DLGFRAME).</summary>
    public bool HasCaption { get; init; }
}

public static class FullscreenPolicy
{
    // Desktop and taskbar windows. After minimizing the last window the desktop becomes the
    // foreground and covers the monitor, and the shell's notification state can read "busy".
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
    };

    private const int QunsRunningD3DFullScreen = 3;
    private const int QunsPresentationMode = 4;

    /// <summary>
    /// True when the widget should hide: the foreground window is an ordinary, visible, non-minimized
    /// window covering the whole monitor the widget is on, or the shell reports an exclusive D3D
    /// fullscreen app or presentation mode. The desktop or taskbar in the foreground never hides it.
    /// QUNS_BUSY is ignored: it is reported with only the desktop in the foreground.
    /// A maximized or captioned window never counts as fullscreen by its bounds: once the native
    /// taskbar auto-hides, an ordinary maximized window covers the whole monitor too.
    /// </summary>
    public static bool ShouldHide(ForegroundInfo? foreground, PixelRect monitor, int shellState)
    {
        if (foreground is not { } fg) return shellState is QunsRunningD3DFullScreen or QunsPresentationMode;
        if (fg.IsOwnWindow || ShellClasses.Contains(fg.ClassName)) return false;
        if (shellState is QunsRunningD3DFullScreen or QunsPresentationMode) return true;
        if (!fg.IsVisible || fg.IsMinimized || fg.IsMaximized || fg.HasCaption) return false;
        return fg.Bounds.Left <= monitor.Left && fg.Bounds.Top <= monitor.Top
            && fg.Bounds.Right >= monitor.Right && fg.Bounds.Bottom >= monitor.Bottom;
    }
}
