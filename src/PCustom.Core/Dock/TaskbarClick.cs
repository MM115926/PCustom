namespace PCustom.Core.Dock;

public enum ClickActionKind { Launch, Activate, Minimize }

public readonly record struct ClickAction(ClickActionKind Kind, nint Window);

public static class TaskbarClick
{
    /// <summary>
    /// What a left click on a dock button does. No windows: launch. One window that is in the
    /// foreground: minimize it. Several windows with one of them in the foreground: activate the next
    /// one (wrapping). Otherwise activate the first window (activation restores a minimized window).
    /// </summary>
    public static ClickAction Decide(IReadOnlyList<WindowInfo> windows, nint foreground)
    {
        if (windows.Count == 0) return new ClickAction(ClickActionKind.Launch, 0);
        var index = -1;
        for (var i = 0; i < windows.Count; i++)
        {
            if (windows[i].Handle == foreground && !windows[i].IsMinimized)
            {
                index = i;
                break;
            }
        }
        if (index < 0) return new ClickAction(ClickActionKind.Activate, windows[0].Handle);
        if (windows.Count == 1) return new ClickAction(ClickActionKind.Minimize, windows[0].Handle);
        return new ClickAction(ClickActionKind.Activate, windows[(index + 1) % windows.Count].Handle);
    }
}
