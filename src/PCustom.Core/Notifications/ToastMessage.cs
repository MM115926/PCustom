namespace PCustom.Core.Notifications;

public sealed record ToastMessage(uint Id, string Title, string Body, DateTimeOffset Time);

public static class ToastReader
{
    public const string HiddenPreviewBody = "Nuevo mensaje";

    public static ToastMessage? Read(uint id, IReadOnlyList<string> texts, DateTimeOffset time)
    {
        var parts = texts.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList();
        if (parts.Count == 0) return null;
        var body = parts.Count > 1 ? string.Join(" ", parts.Skip(1)) : HiddenPreviewBody;
        return new ToastMessage(id, parts[0], body, time);
    }
}
