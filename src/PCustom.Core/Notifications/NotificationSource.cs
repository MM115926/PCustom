namespace PCustom.Core.Notifications;

public enum ListenerAccess { Allowed, Denied, Unspecified }

public sealed record RawToast(uint Id, string AppFamilyName, IReadOnlyList<string> Texts, DateTimeOffset Time,
    string AppDisplayName = "");

public interface INotificationSource
{
    Task<ListenerAccess> RequestAccessAsync();
    ListenerAccess GetAccess();
    Task<IReadOnlyList<RawToast>> GetToastsAsync();
}
