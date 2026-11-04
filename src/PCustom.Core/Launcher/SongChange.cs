namespace PCustom.Core.Launcher;

/// <summary>
/// Tells a new song from the same one reported again: the media session repeats the song on every
/// play, pause and position update. The song playing when PCustom starts is only learnt, not shown.
/// </summary>
public sealed class SongChange
{
    private string? _key;
    private bool _started;

    /// <summary>Feeds the current song (null when nothing plays); true when it is a different song.</summary>
    public bool IsNew(string? title, string? artist)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        var key = $"{title}\n{artist}";
        var changed = _started && key != _key;
        _key = key;
        _started = true;
        return changed;
    }
}
