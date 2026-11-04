namespace PCustom.Core.Launcher;

public enum LimitLevel
{
    None,
    Warning,
    Critical,
}

/// <param name="Window">"5 horas" or "Semana".</param>
public sealed record LimitAlert(string Window, LimitLevel Level, double UsedPercent, DateTimeOffset? ResetsAt);

/// <summary>
/// Warns when a plan limit is nearly used up: from <see cref="WarnAt"/> % a warning, from
/// <see cref="CriticalAt"/> % a critical one. A dismissed alert stays quiet until it gets worse or its
/// window starts over.
/// </summary>
public sealed class LimitAlertTracker
{
    public const double WarnAt = 80;
    public const double CriticalAt = 95;

    private string? _dismissed;

    public LimitAlert? Current { get; private set; }

    /// <returns>Changed: the alert to show is different; Raised: it is new or worse (worth a pulse).</returns>
    public (bool Changed, bool Raised) Apply(ClaudeLimits? limits, DateTimeOffset now)
    {
        var next = Evaluate(limits, now);
        if (next is not null && Key(next) == _dismissed) next = null;
        var raised = next is not null && (Current is null || next.Level > Current.Level);
        var changed = next != Current;
        Current = next;
        return (changed, raised);
    }

    public bool Dismiss()
    {
        if (Current is null) return false;
        _dismissed = Key(Current);
        Current = null;
        return true;
    }

    /// <summary>The most used of the two limits, if it is past the warning line.</summary>
    public static LimitAlert? Evaluate(ClaudeLimits? limits, DateTimeOffset now)
    {
        if (limits is null) return null;
        var candidates = new[] { ("5 horas", limits.FiveHour), ("Semana", limits.Week) }
            .Where(c => c.Item2 is not null)
            .Select(c => (Name: c.Item1, Window: c.Item2!, Used: 100 - c.Item2!.LeftPercent(now)))
            .Where(c => c.Used >= WarnAt)
            .OrderByDescending(c => c.Used)
            .ToList();
        if (candidates.Count == 0) return null;
        var worst = candidates[0];
        var level = worst.Used >= CriticalAt ? LimitLevel.Critical : LimitLevel.Warning;
        return new LimitAlert(worst.Name, level, worst.Used, worst.Window.ResetsAt);
    }

    private static string Key(LimitAlert a) => $"{a.Window}|{a.Level}|{a.ResetsAt?.ToUnixTimeSeconds()}";
}
