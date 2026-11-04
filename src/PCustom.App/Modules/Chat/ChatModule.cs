using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Notifications;
using PCustom.Core.Presentation;

namespace PCustom.App.Modules.Chat;

/// <summary>A chat app's pending messages, read from its Action Center toasts.</summary>
public sealed class ChatModule : IWidgetModule
{
    private static readonly Brush[] Palette =
    {
        Frozen(0x7C, 0x4D, 0xFF), Frozen(0xEF, 0x6C, 0x00), Frozen(0x00, 0x89, 0x7B),
        Frozen(0xD8, 0x1B, 0x60), Frozen(0x1E, 0x88, 0xE5), Frozen(0x6D, 0x8B, 0x2F),
    };

    private readonly INotificationSource _source;
    private readonly ChatTracker _tracker;
    private readonly ChatView _view;
    private readonly string _launchTarget;
    // Apps that leave their toasts in the Action Center after the chat is read (Instagram from Chrome):
    // PCustom removes them itself when a message is clicked or the app comes to the front.
    private readonly Func<bool>? _appInFront;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _polling;
    private bool _accessRequested;

    private static readonly Color WhatsAppGreen = Color.FromRgb(0x25, 0xD3, 0x66);
    private static readonly Color InstagramPink = Color.FromRgb(0xE1, 0x30, 0x6C);

    private ChatModule(string id, string name, Color accent, INotificationSource source, Func<RawToast, bool> matches,
        ChatView view, string launchTarget, Func<bool>? appInFront = null)
    {
        _appInFront = appInFront;
        Id = id;
        Accent = accent;
        DisplayName = name;
        _source = source;
        _tracker = new ChatTracker(matches);
        _view = view;
        _launchTarget = launchTarget;
        _view.MessageClicked += (_, _) => OnMessageClicked();
        _view.MessagesDismissed += (_, ids) => OnMessagesDismissed(ids);
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public static ChatModule WhatsApp(INotificationSource source) => new(
        "whatsapp", "WhatsApp", WhatsAppGreen, source, ChatTracker.IsWhatsApp,
        new ChatView("WhatsApp", Frozen(WhatsAppGreen),
            "¿No llegan nunca? Revisa los avisos de WhatsApp", "ms-settings:notifications"),
        @"shell:AppsFolder\5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", WhatsAppInFront);

    // No desktop app: opening the inbox URL lands in Chrome, or in Instagram installed from Chrome.
    public static ChatModule Instagram(INotificationSource source) => new(
        "instagram", "Instagram", InstagramPink, source, IsInstagramMessage,
        new ChatView("Instagram", Frozen(InstagramPink),
            "¿No llegan nunca? Permite los avisos de Instagram en Chrome y en Windows", "ms-settings:notifications"),
        "https://www.instagram.com/direct/inbox/", InstagramInFront);

    private static readonly HashSet<uint> LoggedSummaries = new();

    // The summary toast is dropped; logged once, so its wording can be checked if a new one slips through.
    private static bool IsInstagramMessage(RawToast t)
    {
        if (!ChatTracker.IsInstagram(t)) return false;
        if (!ChatTracker.IsSummaryNotice(t)) return true;
        if (LoggedSummaries.Add(t.Id)) Log.Info($"instagram: summary toast dropped: {string.Join(" | ", t.Texts)}");
        return false;
    }

    public string Id { get; }
    public string DisplayName { get; }
    public Color Accent { get; }
    public FrameworkElement View => _view;
    public bool HasPending => _tracker.Messages.Count > 0;
    public event EventHandler? PendingChanged;
    public event EventHandler? Pulse;

    public void Start()
    {
        _timer.Start();
        _ = PollAsync();
    }

    public void Stop() => _timer.Stop();

    private async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var access = _accessRequested ? _source.GetAccess() : await _source.RequestAccessAsync();
            _accessRequested = true;
            var hadPending = HasPending;
            if (access != ListenerAccess.Allowed)
            {
                // Forget what was seen, so re-granting access does not pulse for old toasts.
                _tracker.Reset();
                ChatUnread.Set(Id, 0);
                _view.ShowAccessError();
                if (HasPending != hadPending) PendingChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (_appInFront is not null && HasPending && _appInFront())
            {
                MarkRead();
                hadPending = HasPending;
            }
            var update = _tracker.Apply(await _source.GetToastsAsync());
            if (update.Changed || _view.MessageList.ItemsSource is null) _view.Render(BuildViewModels());
            if (HasPending != hadPending) PendingChanged?.Invoke(this, EventArgs.Empty);
            if (update.NewMessages > 0) Pulse?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Log.Error($"{Id} poll", ex);
        }
        finally
        {
            _polling = false;
        }
    }

    private List<ChatGroupVm> BuildViewModels()
    {
        ChatUnread.Set(Id, _tracker.Messages.Count);
        var now = DateTimeOffset.Now;
        return ChatTracker.Group(_tracker.Messages).Select(g => new ChatGroupVm(
            g.Title,
            AvatarStyle.Initial(g.Title),
            Palette[AvatarStyle.PaletteIndex(g.Title, Palette.Length)],
            g.Messages.Select(m => new MessageVm(m.Id, m.Body, AvatarStyle.TimeText(m.Time, now))).ToList())).ToList();
    }

    private void OnMessageClicked()
    {
        Launch();
        if (_appInFront is not null) MarkRead();
    }

    // The chat app is open in front: what it shows counts as read.
    private void MarkRead()
    {
        var hadPending = HasPending;
        foreach (var m in _tracker.Messages.ToList()) RemoveToast(m.Id);
        if (!_tracker.DismissAll()) return;
        _view.Render(BuildViewModels());
        if (HasPending != hadPending) PendingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnMessagesDismissed(IReadOnlyList<uint> ids)
    {
        var hadPending = HasPending;
        var any = false;
        foreach (var id in ids)
        {
            RemoveToast(id);
            any |= _tracker.Dismiss(id);
        }
        if (!any) return;
        _view.Render(BuildViewModels());
        if (HasPending != hadPending) PendingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RemoveToast(uint id)
    {
        try
        {
            _source.Remove(id);
        }
        catch (Exception ex)
        {
            Log.Error($"{Id} remove toast", ex);
        }
    }

    private static bool WhatsAppInFront() => ForegroundProcess() is "WhatsApp.Root" or "WhatsApp";

    private static string? ForegroundProcess()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Instagram has no window class of its own: an Instagram window of Chrome or Edge (the installed
    // app or a tab) is recognised by its title.
    private static bool InstagramInFront()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        var title = new StringBuilder(256);
        GetWindowText(hwnd, title, title.Capacity);
        return title.ToString().Contains("Instagram", StringComparison.OrdinalIgnoreCase)
               && ForegroundProcess() is "chrome" or "msedge";
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    private void Launch()
    {
        try
        {
            if (_launchTarget.StartsWith("shell:", StringComparison.Ordinal))
                Process.Start(new ProcessStartInfo("explorer.exe", _launchTarget) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(_launchTarget) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"launch {Id}", ex);
        }
    }

    private static Brush Frozen(byte r, byte g, byte b) => Frozen(Color.FromRgb(r, g, b));

    private static Brush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Messages waiting per chat app ("whatsapp", "instagram"), for the dock's badges.</summary>
internal static class ChatUnread
{
    private static readonly Dictionary<string, int> Counts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised on the UI thread when a count changes.</summary>
    public static event Action? Changed;

    public static int Of(string id) => Counts.GetValueOrDefault(id);

    public static void Set(string id, int count)
    {
        if (Of(id) == count) return;
        Counts[id] = count;
        Changed?.Invoke();
    }
}
