using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Launcher;
using PCustom.Core.Launcher;

namespace PCustom.App.Modules.Claude;

/// <summary>
/// Lights the edge strip (Claude's orange) when a Claude Code session that was working stops:
/// it finished its turn or waits for an answer. Read from Claude Code's running-session records.
/// </summary>
public sealed class ClaudeModule : IWidgetModule
{
    private static readonly Color Orange = Color.FromRgb(0xD9, 0x77, 0x57);
    private static readonly Color Red = Color.FromRgb(0xE5, 0x53, 0x4B);

    private readonly LimitAlertTracker _limit = new();

    private readonly ClaudeAttention _attention = new();
    private readonly ClaudeView _view;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<int, string> _lastStatus = new();
    private bool _polling;

    public ClaudeModule()
    {
        var accent = new SolidColorBrush(Orange);
        accent.Freeze();
        _view = new ClaudeView(accent);
        _view.Open += vm =>
        {
            Dismiss(vm.Pid);
            ClaudeLauncher.Focus(vm.Pid);
        };
        _view.Dismiss += vm => Dismiss(vm.Pid);
        _view.LimitDismissed += () =>
        {
            if (!_limit.Dismiss()) return;
            _view.ShowLimit(null, Orange, DateTimeOffset.Now);
            PendingChanged?.Invoke(this, EventArgs.Empty);
        };
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public string Id => "claude";
    public string DisplayName => "Claude Code";
    // Red on the strip while a limit is almost used up.
    public Color Accent => _limit.Current?.Level == LimitLevel.Critical ? Red : Orange;
    public FrameworkElement View => _view;
    public bool HasPending => _attention.Waiting.Count > 0 || _limit.Current is not null;
    public event EventHandler? PendingChanged;
    public event EventHandler? Pulse;

    public void Start()
    {
        _timer.Start();
        _ = PollAsync();
    }

    public void Stop()
    {
        _timer.Stop();
    }

    private async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var running = await Task.Run(ClaudeLauncher.RunningSessions);
            LogTransitions(running);
            var hadPending = HasPending;
            var (changed, added) = _attention.Apply(running, DateTimeOffset.Now);
            // Also when only the "hace 3 min" texts moved on: the list itself does not change for that.
            if (changed || _view.WaitingList.ItemsSource is null || Ages(DateTimeOffset.Now) != _renderedAges) Render();
            var level = _limit.Current?.Level;
            var (limitChanged, raised) = _limit.Apply(ClaudeUsageReader.ReadLimits(), DateTimeOffset.Now);
            if (limitChanged) _view.ShowLimit(_limit.Current, Accent, DateTimeOffset.Now);
            if (raised) Log.Info($"claude limit: {_limit.Current!.Window} {_limit.Current.UsedPercent:0}% ({_limit.Current.Level})");
            // A level change recolours the strip even when something was already pending.
            if (HasPending != hadPending || level != _limit.Current?.Level) PendingChanged?.Invoke(this, EventArgs.Empty);
            if (added > 0 || raised) Pulse?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Log.Error("claude poll", ex);
        }
        finally
        {
            _polling = false;
        }
    }

    // Claude Code's status names are not documented: each change is logged (name and state only)
    // so the alert can be checked against what the records really say.
    private void LogTransitions(List<ClaudeRunning> running)
    {
        foreach (var r in running)
        {
            if (_lastStatus.TryGetValue(r.Pid, out var last) && last == r.Status) continue;
            _lastStatus[r.Pid] = r.Status;
            Log.Info($"claude session {r.Name}: status '{r.Status}'");
        }
    }

    private void Dismiss(int pid)
    {
        var hadPending = HasPending;
        if (!_attention.Dismiss(pid)) return;
        Render();
        if (HasPending != hadPending) PendingChanged?.Invoke(this, EventArgs.Empty);
    }

    private string _renderedAges = "";

    private string Ages(DateTimeOffset now) => string.Join("|", _attention.Waiting.Select(w => RelativeTime.Format(w.Since, now)));

    private void Render()
    {
        var now = DateTimeOffset.Now;
        _renderedAges = Ages(now);
        _view.Render(_attention.Waiting.Select(w => new WaitingVm(
            w.Session.SessionId,
            w.Session.Pid,
            Path.GetFileName(w.Session.Cwd.TrimEnd(Path.DirectorySeparatorChar)),
            string.IsNullOrWhiteSpace(w.Session.Name) ? "Ha terminado" : $"{w.Session.Name} · ha terminado",
            RelativeTime.Format(w.Since, now))).ToList());
    }
}
