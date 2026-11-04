namespace PCustom.Core.Launcher;

public sealed record ClaudeWaiting(ClaudeRunning Session, DateTimeOffset Since);

/// <summary>
/// Sessions that need the user: a session that was working (<see cref="ClaudeRunning.IsBusy"/>) and
/// stopped (finished its turn, or waits for an answer or a permission). It stays listed until the
/// session works again, its process ends, the user dismisses it, or <see cref="MaxAge"/> passes
/// (an alert that old is news nobody acted on, not something to surface again later).
/// </summary>
/// <remarks>
/// Tracked per process, not per session id: resuming one session in two terminals gives two
/// processes with the same id, and each must alert (and be named) on its own.
/// </remarks>
public sealed class ClaudeAttention
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);

    private Dictionary<int, bool>? _wasBusy;
    private readonly List<ClaudeWaiting> _waiting = new();

    public IReadOnlyList<ClaudeWaiting> Waiting => _waiting;

    /// <summary>
    /// Feeds the running sessions. The first call only learns their state, so sessions already
    /// idle when PCustom starts do not alert. Returns whether the list changed and how many entries are new.
    /// </summary>
    public (bool Changed, int Added) Apply(IReadOnlyList<ClaudeRunning> running, DateTimeOffset now)
    {
        var firstRun = _wasBusy is null;
        var previous = _wasBusy ?? new Dictionary<int, bool>();
        _wasBusy = running.GroupBy(r => r.Pid).ToDictionary(g => g.Key, g => g.Any(r => r.IsBusy));

        var removed = _waiting.RemoveAll(w => !_wasBusy.TryGetValue(w.Session.Pid, out var busy) || busy
                                              || now - w.Since >= MaxAge);
        var added = 0;
        if (!firstRun)
        {
            foreach (var r in running)
            {
                if (r.IsBusy || !previous.TryGetValue(r.Pid, out var wasBusy) || !wasBusy) continue;
                if (_waiting.Any(w => w.Session.Pid == r.Pid)) continue;
                _waiting.Insert(0, new ClaudeWaiting(r, now));
                added++;
            }
        }
        return (removed > 0 || added > 0, added);
    }

    public bool Dismiss(int pid) => _waiting.RemoveAll(w => w.Session.Pid == pid) > 0;
}
