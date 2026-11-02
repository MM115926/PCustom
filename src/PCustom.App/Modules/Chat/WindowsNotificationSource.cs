using PCustom.App.Diagnostics;
using PCustom.Core.Notifications;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace PCustom.App.Modules.Chat;

public sealed class WindowsNotificationSource : INotificationSource
{
    private readonly UserNotificationListener _listener = UserNotificationListener.Current;
    // Senders already written to the log; only their names are logged, never the toast text.
    private readonly HashSet<string> _seenSenders = new();

    public async Task<ListenerAccess> RequestAccessAsync() => Map(await _listener.RequestAccessAsync());

    public ListenerAccess GetAccess() => Map(_listener.GetAccessStatus());

    public async Task<IReadOnlyList<RawToast>> GetToastsAsync()
    {
        var list = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
        var result = new List<RawToast>(list.Count);
        foreach (var n in list)
        {
            // AppInfo throws for some unpackaged senders (browsers among them); each part is read
            // on its own so a failing family name does not lose the display name.
            var family = Try(() => n.AppInfo?.PackageFamilyName);
            var name = Try(() => n.AppInfo?.DisplayInfo?.DisplayName);
            var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            var texts = binding?.GetTextElements().Select(t => t.Text ?? "").ToList() ?? new List<string>();
            if (_seenSenders.Add($"{family}|{name}")) Log.Info($"toast sender: family='{family}' name='{name}'");
            result.Add(new RawToast(n.Id, family, texts, n.CreationTime, name));
        }
        return result;
    }

    public void Remove(uint id) => _listener.RemoveNotification(id);

    private static string Try(Func<string?> read)
    {
        try
        {
            return read() ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static ListenerAccess Map(UserNotificationListenerAccessStatus s) => s switch
    {
        UserNotificationListenerAccessStatus.Allowed => ListenerAccess.Allowed,
        UserNotificationListenerAccessStatus.Denied => ListenerAccess.Denied,
        _ => ListenerAccess.Unspecified,
    };
}
