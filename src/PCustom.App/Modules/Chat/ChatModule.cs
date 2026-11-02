using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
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
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _polling;
    private bool _accessRequested;

    private static readonly Color WhatsAppGreen = Color.FromRgb(0x25, 0xD3, 0x66);
    private static readonly Color InstagramPink = Color.FromRgb(0xE1, 0x30, 0x6C);

    private ChatModule(string id, string name, Color accent, INotificationSource source, Func<RawToast, bool> matches,
        ChatView view, string launchTarget)
    {
        Id = id;
        Accent = accent;
        DisplayName = name;
        _source = source;
        _tracker = new ChatTracker(matches);
        _view = view;
        _launchTarget = launchTarget;
        _view.MessageClicked += (_, _) => Launch();
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public static ChatModule WhatsApp(INotificationSource source) => new(
        "whatsapp", "WhatsApp", WhatsAppGreen, source, ChatTracker.IsWhatsApp,
        new ChatView("WhatsApp", Frozen(WhatsAppGreen),
            "¿No llegan nunca? Revisa los avisos de WhatsApp", "ms-settings:notifications"),
        @"shell:AppsFolder\5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App");

    // No desktop app: opening the inbox URL lands in Chrome, or in Instagram installed from Chrome.
    public static ChatModule Instagram(INotificationSource source) => new(
        "instagram", "Instagram", InstagramPink, source, ChatTracker.IsInstagram,
        new ChatView("Instagram", Frozen(InstagramPink),
            "¿No llegan nunca? Permite los avisos de Instagram en Chrome y en Windows", "ms-settings:notifications"),
        "https://www.instagram.com/direct/inbox/");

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
                _view.ShowAccessError();
                if (HasPending != hadPending) PendingChanged?.Invoke(this, EventArgs.Empty);
                return;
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

    private List<MessageVm> BuildViewModels()
    {
        var now = DateTimeOffset.Now;
        return _tracker.Messages.Select(m => new MessageVm(
            m.Title,
            m.Body,
            AvatarStyle.TimeText(m.Time, now),
            AvatarStyle.Initial(m.Title),
            Palette[AvatarStyle.PaletteIndex(m.Title, Palette.Length)])).ToList();
    }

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
