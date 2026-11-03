using System.Windows.Threading;

namespace PCustom.App.Shell;

/// <summary>
/// Slows a pointer-polling timer while nothing happens: frame rate while the pointer moves or a
/// hover is in progress, a few ticks a second once it has been still for a moment. The first move
/// after a rest is seen at most one slow tick late, then tracking is back at full rate.
/// </summary>
internal sealed class IdlePacer
{
    private const int StillTicks = 20;
    private readonly DispatcherTimer _timer;
    private readonly TimeSpan _fast;
    private readonly TimeSpan _slow;
    private int _still;

    public IdlePacer(DispatcherTimer timer, TimeSpan slow)
    {
        _timer = timer;
        _fast = timer.Interval;
        _slow = slow;
    }

    public void Report(bool active)
    {
        if (active)
        {
            _still = 0;
            if (_timer.Interval != _fast) _timer.Interval = _fast;
        }
        else if (++_still >= StillTicks && _timer.Interval != _slow)
        {
            _timer.Interval = _slow;
        }
    }
}
