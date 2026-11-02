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

    private readonly ClaudeAttention _attention = new();
    private readonly ClaudeView _view;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, string> _lastStatus = new(StringComparer.OrdinalIgnoreCase);
    private bool _polling;

    public ClaudeModule()
    {
        var accent = new SolidColorBrush(Orange);
        accent.Freeze();
        _view = new ClaudeView(accent);
        _view.Open += vm =>
        {
            Dismiss(vm.SessionId);
            ClaudeLauncher.Focus(vm.Pid);
        };
        _view.Dismiss += vm => Dismiss(vm.SessionId);
        _timer.Tick += async (_, _) => await PollAsync();
        _usageTimer.Tick += async (_, _) => await RefreshUsageAsync();
        _view.IsVisibleChanged += (_, _) => UpdateUsageTimer();
        _view.Section.ExpandedChanged += (_, _) => UpdateUsageTimer();
    }

    // Usage is read only while the panel shows it: the transcripts are large.
    private readonly DispatcherTimer _usageTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly ClaudeUsageReader _usage = ClaudeUsageReader.Shared;
    private bool _started;
    private bool _readingUsage;

    private void UpdateUsageTimer()
    {
        var on = _started && _view.IsVisible && _view.Section.IsExpanded;
        if (on == _usageTimer.IsEnabled) return;
        _usageTimer.IsEnabled = on;
        if (on) _ = RefreshUsageAsync();
    }

    private async Task RefreshUsageAsync()
    {
        _view.ShowLimits(ClaudeUsageReader.ReadLimits(), DateTimeOffset.Now);
        if (_readingUsage) return;
        _readingUsage = true;
        try
        {
            var started = DateTime.UtcNow;
            var summary = await Task.Run(_usage.Refresh);
            var took = DateTime.UtcNow - started;
            if (took > TimeSpan.FromSeconds(1)) Log.Info($"claude usage: read in {took.TotalSeconds:0.0} s");
            _view.ShowUsage(summary);
        }
        catch (Exception ex)
        {
            Log.Error("claude usage", ex);
        }
        finally
        {
            _readingUsage = false;
        }
    }

    public string Id => "claude";
    public string DisplayName => "Claude Code";
    public Color Accent => Orange;
    public FrameworkElement View => _view;
    public bool HasPending => _attention.Waiting.Count > 0;
    public event EventHandler? PendingChanged;
    public event EventHandler? Pulse;

    public void Start()
    {
        _started = true;
        _timer.Start();
        _ = PollAsync();
        UpdateUsageTimer();
    }

    public void Stop()
    {
        _started = false;
        _timer.Stop();
        UpdateUsageTimer();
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
            if (changed || _view.WaitingList.ItemsSource is null) Render();
            if (HasPending != hadPending) PendingChanged?.Invoke(this, EventArgs.Empty);
            if (added > 0) Pulse?.Invoke(this, EventArgs.Empty);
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
            if (_lastStatus.TryGetValue(r.SessionId, out var last) && last == r.Status) continue;
            _lastStatus[r.SessionId] = r.Status;
            Log.Info($"claude session {r.Name}: status '{r.Status}'");
        }
    }

    private void Dismiss(string sessionId)
    {
        var hadPending = HasPending;
        if (!_attention.Dismiss(sessionId)) return;
        Render();
        if (HasPending != hadPending) PendingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Render()
    {
        var now = DateTimeOffset.Now;
        _view.Render(_attention.Waiting.Select(w => new WaitingVm(
            w.Session.SessionId,
            w.Session.Pid,
            Path.GetFileName(w.Session.Cwd.TrimEnd(Path.DirectorySeparatorChar)),
            string.IsNullOrWhiteSpace(w.Session.Name) ? "Ha terminado" : $"{w.Session.Name} · ha terminado",
            RelativeTime.Format(w.Since, now))).ToList());
    }
}
