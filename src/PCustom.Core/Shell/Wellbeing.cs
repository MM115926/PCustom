namespace PCustom.Core.Shell;

/// <summary>The last minute of pings: average, best, worst and how many got no answer.</summary>
public readonly record struct PingSummary(long? Average, long? Best, long? Worst, int LossPercent, int Count)
{
    /// <param name="samples">Round trips in ms, null for a ping with no answer.</param>
    public static PingSummary Of(IReadOnlyCollection<long?> samples)
    {
        if (samples.Count == 0) return new(null, null, null, 0, 0);
        var answered = samples.Where(s => s is not null).Select(s => s!.Value).ToList();
        var loss = (int)Math.Round(100.0 * (samples.Count - answered.Count) / samples.Count);
        if (answered.Count == 0) return new(null, null, null, loss, samples.Count);
        return new((long)Math.Round(answered.Average()), answered.Min(), answered.Max(), loss, samples.Count);
    }
}

/// <summary>
/// The 20-20-20 rule: after 20 minutes in front of the screen, look 20 feet (6 m) away for 20
/// seconds. A pause of a few minutes away from the PC counts as the rest and starts the count again.
/// </summary>
public sealed class EyeBreak
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(20);
    public static readonly TimeSpan AwayResets = TimeSpan.FromMinutes(5);

    private DateTimeOffset? _since;

    /// <summary>True when it is time for a break; the count then starts again.</summary>
    /// <param name="idle">Time since the last keyboard or mouse input.</param>
    public bool Next(DateTimeOffset now, TimeSpan idle)
    {
        if (idle >= AwayResets || _since is null)
        {
            _since = now;
            return false;
        }
        if (now - _since < Every) return false;
        _since = now;
        return true;
    }

    /// <summary>Starts the count again (a reminder not shown while something filled the screen).</summary>
    public void Restart(DateTimeOffset now) => _since = now;
}
