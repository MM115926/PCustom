namespace PCustom.Core.Dock;

public enum TrayCheck
{
    /// <summary>The tracked tray window still exists.</summary>
    Alive,
    /// <summary>The tracked window is gone but this process owns another one: track that instead.</summary>
    Adopt,
    /// <summary>Gone with no replacement yet; one more check decides.</summary>
    Waiting,
    /// <summary>Gone on consecutive checks: the dock has no tray and must stop.</summary>
    Lost,
}

/// <summary>
/// Decides when ManagedShell's own Shell_TrayWnd counts as lost. A WM_CLOSE from outside (e.g.
/// <c>taskkill</c> without <c>/F</c>) destroys it while the rest of the dock keeps running and the
/// native taskbar stays hidden, so the dock watches it. Two consecutive misses are required so a
/// window being recreated between checks is never mistaken for a loss.
/// </summary>
public sealed class TrayWindowWatch
{
    public const int MissesBeforeLost = 2;
    private int _misses;

    public TrayCheck Check(bool trackedAlive, bool replacementExists)
    {
        if (trackedAlive)
        {
            _misses = 0;
            return TrayCheck.Alive;
        }
        if (replacementExists)
        {
            _misses = 0;
            return TrayCheck.Adopt;
        }
        _misses++;
        return _misses >= MissesBeforeLost ? TrayCheck.Lost : TrayCheck.Waiting;
    }
}
