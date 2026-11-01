using PCustom.Core.Notifications;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace PCustom.App.Modules.WhatsApp;

public sealed class WindowsNotificationSource : INotificationSource
{
    private readonly UserNotificationListener _listener = UserNotificationListener.Current;

    public async Task<ListenerAccess> RequestAccessAsync() => Map(await _listener.RequestAccessAsync());

    public ListenerAccess GetAccess() => Map(_listener.GetAccessStatus());

    public async Task<IReadOnlyList<RawToast>> GetToastsAsync()
    {
        var list = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
        var result = new List<RawToast>(list.Count);
        foreach (var n in list)
        {
            string family;
            try
            {
                family = n.AppInfo?.PackageFamilyName ?? "";
            }
            catch (Exception)
            {
                // AppInfo throws for some unpackaged senders; they are never WhatsApp, so skip the id.
                family = "";
            }
            var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            var texts = binding?.GetTextElements().Select(t => t.Text ?? "").ToList() ?? new List<string>();
            result.Add(new RawToast(n.Id, family, texts, n.CreationTime));
        }
        return result;
    }

    private static ListenerAccess Map(UserNotificationListenerAccessStatus s) => s switch
    {
        UserNotificationListenerAccessStatus.Allowed => ListenerAccess.Allowed,
        UserNotificationListenerAccessStatus.Denied => ListenerAccess.Denied,
        _ => ListenerAccess.Unspecified,
    };
}
