using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Notifications;
using PCustom.Core.Presentation;

namespace PCustom.App.Modules.WhatsApp;

public sealed class WhatsAppModule : IWidgetModule
{
    private const string WhatsAppAumid = "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App";

    private static readonly Brush[] Palette =
    {
        Frozen(0x7C, 0x4D, 0xFF), Frozen(0xEF, 0x6C, 0x00), Frozen(0x00, 0x89, 0x7B),
        Frozen(0xD8, 0x1B, 0x60), Frozen(0x1E, 0x88, 0xE5), Frozen(0x6D, 0x8B, 0x2F),
    };

    private readonly INotificationSource _source;
    private readonly WhatsAppTracker _tracker = new();
    private readonly WhatsAppView _view = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _polling;
    private bool _accessRequested;

    public WhatsAppModule(INotificationSource source)
    {
        _source = source;
        _view.MessageClicked += (_, _) => LaunchWhatsApp();
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public string Id => "whatsapp";
    public string DisplayName => "WhatsApp";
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
            Log.Error("whatsapp poll", ex);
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

    private static void LaunchWhatsApp()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{WhatsAppAumid}") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("launch whatsapp", ex);
        }
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
