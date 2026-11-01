using System.Windows;
using PCustom.App.Diagnostics;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace PCustom.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var listener = UserNotificationListener.Current;
            var access = await listener.RequestAccessAsync();
            var count = -1;
            var whatsapp = -1;
            if (access == UserNotificationListenerAccessStatus.Allowed)
            {
                var list = await listener.GetNotificationsAsync(NotificationKinds.Toast);
                count = list.Count;
                whatsapp = list.Count(n =>
                {
                    try { return (n.AppInfo?.PackageFamilyName ?? "").StartsWith("5319275A.WhatsAppDesktop"); }
                    catch { return false; }
                });
            }
            Log.Info($"SPIKE access={access} toasts={count} whatsapp={whatsapp}");
        }
        catch (Exception ex)
        {
            Log.Error("SPIKE", ex);
        }
        Shutdown();
    }
}
