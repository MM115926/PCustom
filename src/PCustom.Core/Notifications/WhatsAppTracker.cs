namespace PCustom.Core.Notifications;

public sealed record TrackerUpdate(bool Changed, int NewMessages);

public sealed class WhatsAppTracker
{
    public const string FamilyPrefix = "5319275A.WhatsAppDesktop";

    private HashSet<uint>? _known;
    private readonly List<ToastMessage> _messages = new();

    public IReadOnlyList<ToastMessage> Messages => _messages;

    public TrackerUpdate Apply(IReadOnlyList<RawToast> toasts)
    {
        var mine = toasts
            .Where(t => t.AppFamilyName.StartsWith(FamilyPrefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var ids = mine.Select(t => t.Id).ToList();
        var firstRun = _known is null;
        var diff = NotificationDiff.Compute(_known ?? new HashSet<uint>(), ids);
        _known = ids.ToHashSet();

        var removed = diff.Removed.ToHashSet();
        _messages.RemoveAll(m => removed.Contains(m.Id));

        var added = diff.Added.ToHashSet();
        foreach (var t in mine.Where(t => added.Contains(t.Id)).OrderBy(t => t.Time))
        {
            var msg = ToastReader.Read(t.Id, t.Texts, t.Time);
            if (msg is not null) _messages.Insert(0, msg);
        }

        var changed = diff.Added.Count > 0 || diff.Removed.Count > 0;
        return new TrackerUpdate(changed, firstRun ? 0 : diff.Added.Count);
    }
}
