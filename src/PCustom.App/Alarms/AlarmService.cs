using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Alarms;
using PCustom.Core.Settings;

namespace PCustom.App.Alarms;

/// <summary>
/// Runs the alarms and timers kept in the settings. The timer is set for the next one due (at most
/// 30 s ahead, so a clock change or a wake from sleep is noticed soon), not polled every second.
/// </summary>
internal sealed class AlarmService
{
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan SnoozeTime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PowerCountdown = TimeSpan.FromSeconds(30);

    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly DispatcherTimer _timer = new();

    public static AlarmService? Current { get; private set; }

    public AlarmService(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        _timer.Tick += (_, _) => Check();
        Current = this;
    }

    /// <summary>Raised after any change (added, edited, fired), so an open list re-renders.</summary>
    public event Action? Changed;

    public IReadOnlyList<AlarmItem> Items => _settings.Alarms;

    public bool IsFull => _settings.Alarms.Count >= AlarmSchedule.MaxItems;

    public void Start() => Check();

    public void Stop() => _timer.Stop();

    public void Add(AlarmItem item)
    {
        if (IsFull) return;
        _settings.Alarms.Add(item);
        Log.Info($"alarm: added {Describe(item)}");
        Commit();
    }

    /// <summary>Applies an edit made to an item of the list (already changed in place).</summary>
    public void Update(AlarmItem item)
    {
        Log.Info($"alarm: edited {Describe(item)}");
        Commit();
    }

    public void Remove(AlarmItem item)
    {
        if (_settings.Alarms.Remove(item)) Commit();
    }

    public void SetEnabled(AlarmItem item, bool on)
    {
        AlarmSchedule.SetEnabled(item, on, DateTimeOffset.Now);
        Commit();
    }

    public void Snooze(AlarmAction action)
    {
        AlarmSchedule.Snooze(_settings.Alarms, action, SnoozeTime, DateTimeOffset.Now);
        Commit();
    }

    private void Commit()
    {
        Save();
        Check();
        Changed?.Invoke();
    }

    private void Check()
    {
        _timer.Stop();
        var now = DateTimeOffset.Now;
        var due = AlarmSchedule.Due(_settings.Alarms, now);
        foreach (var item in due)
        {
            var at = item.DueAt;
            var outcome = AlarmSchedule.Fire(_settings.Alarms, item, now);
            Log.Info($"alarm: {(outcome == FireOutcome.Fire ? "fired" : "missed")} {Describe(item)}");
            Run(item, outcome, at);
        }
        if (due.Count > 0)
        {
            Save();
            Changed?.Invoke();
        }
        var next = _settings.Alarms.Where(i => i.Enabled && i.DueAt is not null).Min(i => i.DueAt);
        if (next is null) return;
        var wait = next.Value - DateTimeOffset.Now;
        _timer.Interval = wait < TimeSpan.FromMilliseconds(200) ? TimeSpan.FromMilliseconds(200)
            : wait > MaxWait ? MaxWait : wait;
        _timer.Start();
    }

    private void Run(AlarmItem item, FireOutcome outcome, DateTimeOffset? dueAt)
    {
        var title = item.Kind == AlarmKind.Timer
            ? $"Temporizador de {FormatDuration(item.Duration)}"
            : $"Alarma de las {TimeOf(item.MinuteOfDay)}";
        if (outcome == FireOutcome.Missed)
        {
            AlarmNotice.ShowToast(title,
                $"Iba a {AlarmSchedule.ActionName(item.Action).ToLowerInvariant()} el PC a las {dueAt?.ToLocalTime():HH:mm}, "
                + "pero estaba apagado o dormido. No se ha hecho nada.", null);
            return;
        }
        switch (item.Action)
        {
            case AlarmAction.Toast:
                AlarmNotice.ShowToast(title, "Ha llegado la hora.", () => Snooze(AlarmAction.Toast));
                break;
            case AlarmAction.Center:
                AlarmNotice.ShowCenter(title, () => Snooze(AlarmAction.Center));
                break;
            case AlarmAction.Lock:
                AlarmNotice.ShowToast(title, "PC bloqueado.", null);
                TaskbarNative.LockWorkStation();
                break;
            default:
                AlarmNotice.ShowCountdown(title, item.Action, PowerCountdown, () => DoPower(item.Action));
                break;
        }
    }

    private static void DoPower(AlarmAction action)
    {
        Log.Info($"alarm: power {action}");
        try
        {
            switch (action)
            {
                case AlarmAction.Sleep:
                    TaskbarNative.SetSuspendState(false, false, false);
                    break;
                case AlarmAction.Shutdown:
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
                    break;
                case AlarmAction.Restart:
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
                    break;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("alarm: power action", ex);
            AlarmNotice.ShowToast("No se pudo completar", $"Windows no dejó {AlarmSchedule.ActionName(action).ToLowerInvariant()} el PC.", null);
        }
    }

    private void Save()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("alarm: settings save", ex);
        }
    }

    public static string TimeOf(int minuteOfDay) => $"{minuteOfDay / 60:00}:{minuteOfDay % 60:00}";

    public static string FormatDuration(TimeSpan d) =>
        d.TotalHours >= 1
            ? d.Minutes == 0 ? $"{(int)d.TotalHours} h" : $"{(int)d.TotalHours} h {d.Minutes} min"
            : d.TotalMinutes >= 1 ? $"{(int)d.TotalMinutes} min" : $"{d.Seconds} s";

    private static string Describe(AlarmItem i) =>
        (i.Kind == AlarmKind.Timer ? $"timer {FormatDuration(i.Duration)}" : $"alarm {TimeOf(i.MinuteOfDay)}{(i.Daily ? " daily" : "")}")
        + $" {i.Action}";
}
