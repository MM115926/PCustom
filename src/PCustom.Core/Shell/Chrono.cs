namespace PCustom.Core.Shell;

/// <summary>
/// A stopwatch: started, paused and resumed, with laps. Time is passed in, so it is testable and
/// unaffected by the clock being changed (callers pass a monotonic reading).
/// </summary>
public sealed class Chrono
{
    private readonly List<TimeSpan> _laps = new();
    private TimeSpan _banked;
    private TimeSpan? _since;

    public bool Running => _since is not null;

    /// <summary>Started at least once and not reset.</summary>
    public bool Used => Running || _banked > TimeSpan.Zero || _laps.Count > 0;

    /// <summary>Total time at each lap, oldest first.</summary>
    public IReadOnlyList<TimeSpan> Laps => _laps;

    public TimeSpan Elapsed(TimeSpan now) => _banked + (_since is { } s ? now - s : TimeSpan.Zero);

    public void Start(TimeSpan now) => _since ??= now;

    public void Pause(TimeSpan now)
    {
        if (_since is not { } s) return;
        _banked += now - s;
        _since = null;
    }

    public void Lap(TimeSpan now)
    {
        if (Running) _laps.Add(Elapsed(now));
    }

    public void Reset()
    {
        _banked = TimeSpan.Zero;
        _since = null;
        _laps.Clear();
    }

    /// <summary>The time of lap <paramref name="index"/> alone (since the previous lap).</summary>
    public TimeSpan Split(int index) => _laps[index] - (index > 0 ? _laps[index - 1] : TimeSpan.Zero);

    /// <summary>"03:12,4", "1:03:12,4" from an hour; without tenths: "03:12".</summary>
    public static string Format(TimeSpan t, bool tenths = true)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        var head = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
        return tenths ? $"{head},{t.Milliseconds / 100}" : head;
    }
}
