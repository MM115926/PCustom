namespace PCustom.Core.Launcher;

public sealed record ClaudeWaiting(ClaudeRunning Session, DateTimeOffset Since);

/// <summary>
/// Sessions that need the user: a session that was working (<see cref="ClaudeRunning.IsBusy"/>) and
/// stopped (finished its turn, or waits for an answer or a permission). It stays listed until the
/// session works again, its process ends, or the user dismisses it.
/// </summary>
public sealed class ClaudeAttention
{
    private Dictionary<string, bool>? _wasBusy;
    private readonly List<ClaudeWaiting> _waiting = new();

    public IReadOnlyList<ClaudeWaiting> Waiting => _waiting;

    /// <summary>
    /// Feeds the running sessions. The first call only learns their state, so sessions already
    /// idle when PCustom starts do not alert. Returns whether the list changed and how many entries are new.
    /// </summary>
    public (bool Changed, int Added) Apply(IReadOnlyList<ClaudeRunning> running, DateTimeOffset now)
    {
        var firstRun = _wasBusy is null;
        var previous = _wasBusy ?? new Dictionary<string, bool>();
        _wasBusy = running.GroupBy(r => r.SessionId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Any(r => r.IsBusy), StringComparer.OrdinalIgnoreCase);

        var removed = _waiting.RemoveAll(w => !_wasBusy.TryGetValue(w.Session.SessionId, out var busy) || busy);
        var added = 0;
        if (!firstRun)
        {
            foreach (var r in running)
            {
                if (r.IsBusy || !previous.TryGetValue(r.SessionId, out var wasBusy) || !wasBusy) continue;
                if (_waiting.Any(w => string.Equals(w.Session.SessionId, r.SessionId, StringComparison.OrdinalIgnoreCase)))
                    continue;
                _waiting.Insert(0, new ClaudeWaiting(r, now));
                added++;
            }
        }
        return (removed > 0 || added > 0, added);
    }

    public bool Dismiss(string sessionId) =>
        _waiting.RemoveAll(w => string.Equals(w.Session.SessionId, sessionId, StringComparison.OrdinalIgnoreCase)) > 0;
}
