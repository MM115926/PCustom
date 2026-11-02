namespace PCustom.Core.Shell;

public enum HoverState { Collapsed, Expanded }

public sealed class HoverController
{
    private readonly TimeSpan _dwell;
    private readonly TimeSpan _grace;
    private TimeSpan? _insideSince;
    private TimeSpan? _outsideSince;

    public HoverController(TimeSpan dwell, TimeSpan grace)
    {
        _dwell = dwell;
        _grace = grace;
    }

    public HoverState State { get; private set; } = HoverState.Collapsed;

    /// <summary>
    /// Feeds one pointer sample with the pointer's speed (see <see cref="PointerSpeed"/>). While
    /// collapsed, a pointer faster than <paramref name="restSpeed"/> is treated as
    /// passing through (e.g. flicked onto a neighbouring monitor) and does not count as inside.
    /// Returns true when <see cref="State"/> changed.
    /// </summary>
    public bool Update(bool pointerInside, double speed, double restSpeed, TimeSpan now)
    {
        var resting = speed <= restSpeed;
        return Update(pointerInside && (resting || State == HoverState.Expanded), now);
    }

    /// <summary>Feeds one pointer sample. Returns true when <see cref="State"/> changed.</summary>
    public bool Update(bool pointerInside, TimeSpan now)
    {
        if (pointerInside)
        {
            _outsideSince = null;
            _insideSince ??= now;
            if (State == HoverState.Collapsed && now - _insideSince.Value >= _dwell)
            {
                State = HoverState.Expanded;
                return true;
            }
        }
        else
        {
            _insideSince = null;
            _outsideSince ??= now;
            if (State == HoverState.Expanded && now - _outsideSince.Value >= _grace)
            {
                State = HoverState.Collapsed;
                return true;
            }
        }
        return false;
    }

    public void ForceCollapse()
    {
        State = HoverState.Collapsed;
        _insideSince = null;
        _outsideSince = null;
    }
}
