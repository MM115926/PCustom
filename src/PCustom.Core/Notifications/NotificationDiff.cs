namespace PCustom.Core.Notifications;

public sealed record DiffResult(IReadOnlyList<uint> Added, IReadOnlyList<uint> Removed);

public static class NotificationDiff
{
    public static DiffResult Compute(IReadOnlyCollection<uint> previous, IReadOnlyCollection<uint> current)
    {
        var prev = previous.ToHashSet();
        var cur = current.ToHashSet();
        var added = current.Where(id => !prev.Contains(id)).Distinct().ToList();
        var removed = previous.Where(id => !cur.Contains(id)).Distinct().ToList();
        return new DiffResult(added, removed);
    }
}
