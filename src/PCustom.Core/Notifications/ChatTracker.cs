namespace PCustom.Core.Notifications;

public sealed record TrackerUpdate(bool Changed, int NewMessages);

/// <summary>The pending messages of one chat, newest first.</summary>
public sealed record ChatGroup(string Title, IReadOnlyList<ToastMessage> Messages);

/// <summary>Follows the Action Center toasts of one chat app (picked by <see cref="Matches"/>).</summary>
public sealed class ChatTracker
{
    public const string WhatsAppFamilyPrefix = "5319275A.WhatsAppDesktop";
    public const string InstagramSite = "instagram.com";

    private readonly Func<RawToast, bool> _matches;
    private HashSet<uint>? _known;
    private readonly List<ToastMessage> _messages = new();

    public ChatTracker(Func<RawToast, bool> matches) => _matches = matches;

    public static bool IsWhatsApp(RawToast t) =>
        t.AppFamilyName.StartsWith(WhatsAppFamilyPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Instagram has no desktop app: its toasts come from Chrome, either from a tab (sender "Google
    /// Chrome", the site in the attribution text) or from Instagram installed as an app (sender
    /// "Instagram"). The site must be a line of its own (Chrome's attribution), never part of a
    /// message: a WhatsApp message with an Instagram link is still WhatsApp's.
    /// </summary>
    public static bool IsInstagram(RawToast t) =>
        !IsWhatsApp(t)
        && (t.AppDisplayName.Contains("Instagram", StringComparison.OrdinalIgnoreCase)
            || t.Texts.Any(IsSiteLine));

    /// <summary>
    /// Instagram sends a summary toast ("Tienes 2 mensajes nuevos") next to the one with the message
    /// itself. Only whole lines that read like that summary match, so a message quoting it in a
    /// sentence ("Ana: tienes mensajes nuevos?") is kept.
    /// </summary>
    public static bool IsSummaryNotice(RawToast t) =>
        t.Texts.Any(x => SummaryLine.IsMatch(x.Trim()) || UnreadLine.IsMatch(x.Trim()));

    private static readonly System.Text.RegularExpressions.Regex UnreadLine = new(
        @"^(tienes|you have)\s+(\d+\s+)?(unread\s+)?(notificaciones|notifications)(\s+no\s+le[ií]das)?\s*[.!]?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly System.Text.RegularExpressions.Regex SummaryLine = new(
        @"^(\(\d+\)\s*)?((tienes|you have)\s+)?(un|una|\d+|a|an)?\s*((nuevos?|new)\s+)?(mensajes?|messages?|solicitud(es)?\s+de\s+mensajes?|message\s+requests?)(\s+nuevos?)?(\s+new)?\s*[.!]?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static bool IsInstagramMessage(RawToast t) => IsInstagram(t) && !IsSummaryNotice(t);

    /// <summary>Messages by chat (the toast title: a person or a group), newest chat and message first.</summary>
    public static IReadOnlyList<ChatGroup> Group(IReadOnlyList<ToastMessage> newestFirst) =>
        newestFirst
            .GroupBy(m => m.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new ChatGroup(g.First().Title, g.ToList()))
            .ToList();

    public IReadOnlyList<ToastMessage> Messages => _messages;

    /// <summary>Forgets every toast, so the next <see cref="Apply"/> is a first run (no new count).</summary>
    public void Reset()
    {
        _known = null;
        _messages.Clear();
    }

    /// <summary>
    /// Drops one message from the list. Its toast stays known, so it does not come back on the next
    /// <see cref="Apply"/> even if removing it from the Action Center failed.
    /// </summary>
    public bool Dismiss(uint id) => _messages.RemoveAll(m => m.Id == id) > 0;

    /// <summary>Drops every message (the chat app was read); their toasts stay known.</summary>
    public bool DismissAll()
    {
        var any = _messages.Count > 0;
        _messages.Clear();
        return any;
    }

    public TrackerUpdate Apply(IReadOnlyList<RawToast> toasts)
    {
        var mine = toasts
            .Where(_matches)
            .DistinctBy(t => t.Id)
            .ToList();
        var ids = mine.Select(t => t.Id).ToList();
        var firstRun = _known is null;
        var diff = NotificationDiff.Compute(_known ?? new HashSet<uint>(), ids);
        _known = ids.ToHashSet();

        // WhatsApp keeps a single toast: each new message replaces the last one. A toast that goes away
        // is therefore no sign that its message was read; only the app having no toast left is (the
        // chat was read, or the Action Center cleared).
        var changed = diff.Added.Count > 0 || diff.Removed.Count > 0;
        if (ids.Count == 0 && _messages.Count > 0)
        {
            _messages.Clear();
            changed = true;
        }

        var added = diff.Added.ToHashSet();
        var inserted = 0;
        foreach (var t in mine.Where(t => added.Contains(t.Id)).OrderBy(t => t.Time))
        {
            var msg = ToastReader.Read(t.Id, t.Texts.Where(x => !IsSiteLine(x)).ToList(), t.Time);
            if (msg is null) continue;
            _messages.Insert(0, msg);
            inserted++;
        }

        return new TrackerUpdate(changed, firstRun ? 0 : inserted);
    }

    // Browser toasts carry the site as their last text; it is not part of the message.
    private static bool IsSiteLine(string text) =>
        string.Equals(text.Trim(), InstagramSite, StringComparison.OrdinalIgnoreCase)
        || string.Equals(text.Trim(), "www." + InstagramSite, StringComparison.OrdinalIgnoreCase);
}
