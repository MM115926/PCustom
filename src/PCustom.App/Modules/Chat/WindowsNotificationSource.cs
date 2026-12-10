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

    // Every read below is a cross-process call into the notification platform, made on the UI
    // thread: the WhatsApp and Instagram modules share one read per second, a toast is decoded once
    // (its id is stable while it lives), and the access status is asked for now and then.
    private static readonly TimeSpan ShareWindow = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan AccessRecheck = TimeSpan.FromSeconds(10);
    private readonly Dictionary<uint, RawToast> _decoded = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private Task<IReadOnlyList<RawToast>>? _read;
    private TimeSpan _readAt = TimeSpan.MinValue;
    private ListenerAccess? _access;
    private TimeSpan _accessAt;

    // Reading other apps' notifications needs the package identity; a per-user install has none.
    public async Task<ListenerAccess> RequestAccessAsync()
    {
        if (!PCustom.App.Shell.AppPackage.IsPackaged) return ListenerAccess.Denied;
        _access = Map(await _listener.RequestAccessAsync());
        _accessAt = _clock.Elapsed;
        return _access.Value;
    }

    public ListenerAccess GetAccess()
    {
        if (!PCustom.App.Shell.AppPackage.IsPackaged) return ListenerAccess.Denied;
        if (_access is { } known && _clock.Elapsed - _accessAt < AccessRecheck) return known;
        _access = Map(_listener.GetAccessStatus());
        _accessAt = _clock.Elapsed;
        return _access.Value;
    }

    public Task<IReadOnlyList<RawToast>> GetToastsAsync()
    {
        if (_read is not null && (!_read.IsCompleted || _clock.Elapsed - _readAt < ShareWindow)) return _read;
        _readAt = _clock.Elapsed;
        return _read = ReadAsync();
    }

    private async Task<IReadOnlyList<RawToast>> ReadAsync()
    {
        var list = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
        var result = new List<RawToast>(list.Count);
        var alive = new HashSet<uint>();
        foreach (var n in list)
        {
            alive.Add(n.Id);
            if (!_decoded.TryGetValue(n.Id, out var toast))
            {
                toast = Decode(n);
                _decoded[n.Id] = toast;
            }
            result.Add(toast);
        }
        foreach (var gone in _decoded.Keys.Where(id => !alive.Contains(id)).ToList()) _decoded.Remove(gone);
        return result;
    }

    private RawToast Decode(UserNotification n)
    {
        // AppInfo throws for some unpackaged senders (browsers among them); each part is read
        // on its own so a failing family name does not lose the display name.
        var family = Try(() => n.AppInfo?.PackageFamilyName);
        var name = Try(() => n.AppInfo?.DisplayInfo?.DisplayName);
        var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
        var texts = binding?.GetTextElements().Select(t => t.Text ?? "").ToList() ?? new List<string>();
        if (_seenSenders.Add($"{family}|{name}")) Log.Info($"toast sender: family='{family}' name='{name}'");
        return new RawToast(n.Id, family, texts, n.CreationTime, name);
    }

    public void Remove(uint id)
    {
        _listener.RemoveNotification(id);
        _decoded.Remove(id);
        // The shared read may still list it: the next one starts fresh.
        if (_read?.IsCompleted == true) _read = null;
    }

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
