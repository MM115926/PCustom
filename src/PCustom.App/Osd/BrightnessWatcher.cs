using System.Management;
using System.Windows.Threading;
using PCustom.App.Diagnostics;

namespace PCustom.App.Osd;

/// <summary>
/// The built-in screen's brightness, through the same WMI provider Windows' brightness keys and
/// slider drive. External monitors are not covered (they are set over DDC/CI, not here).
/// </summary>
internal sealed class BrightnessWatcher : IDisposable
{
    private const string Scope = @"root\wmi";
    // WMI reports PCustom's own changes too (each step of a drag): any landing this soon after a set
    // is taken for ours.
    private static readonly TimeSpan OwnEcho = TimeSpan.FromMilliseconds(600);

    private readonly Dispatcher _ui;
    private ManagementEventWatcher? _events;
    private DateTime _lastSet = DateTime.MinValue;
    private readonly object _gate = new();
    private int _wanted = -1;
    private bool _writing;

    public BrightnessWatcher(Dispatcher ui) => _ui = ui;

    /// <summary>Raised on the UI thread with the new level (0-100); true when it came from outside PCustom.</summary>
    public event Action<int, bool>? Changed;

    public bool Available { get; private set; }
    public int Level { get; private set; }

    public void Start()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope, "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE");
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    Level = Convert.ToInt32(o["CurrentBrightness"]);
                    Available = true;
                }
            }
            if (!Available)
            {
                Log.Info("brightness: no built-in screen");
                return;
            }
            _events = new ManagementEventWatcher(Scope, "SELECT * FROM WmiMonitorBrightnessEvent");
            _events.EventArrived += OnEvent;
            _events.Start();
        }
        catch (ManagementException ex)
        {
            Log.Error("brightness: watch", ex);
            Available = false;
        }
    }

    public void SetLevel(int level)
    {
        level = Math.Clamp(level, 0, 100);
        if (!Available || level == Level) return;
        Level = level;
        _lastSet = DateTime.UtcNow;
        // WMI calls block for a moment: written off the UI thread, and a drag faster than WMI only
        // writes its latest value.
        lock (_gate)
        {
            _wanted = level;
            if (_writing) return;
            _writing = true;
        }
        Task.Run(Write);
    }

    private void Write()
    {
        while (true)
        {
            int level;
            lock (_gate)
            {
                if (_wanted < 0)
                {
                    _writing = false;
                    return;
                }
                level = _wanted;
                _wanted = -1;
            }
            try
            {
                using var searcher = new ManagementObjectSearcher(Scope, "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE");
                foreach (ManagementObject o in searcher.Get())
                {
                    using (o) o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)level });
                }
            }
            catch (ManagementException ex)
            {
                Log.Error("brightness: set", ex);
            }
            _ui.BeginInvoke(() => _lastSet = DateTime.UtcNow);
        }
    }

    public void Dispose()
    {
        try
        {
            _events?.Stop();
        }
        catch (ManagementException)
        {
        }
        _events?.Dispose();
        _events = null;
    }

    // Raised on a WMI thread.
    private void OnEvent(object sender, EventArrivedEventArgs e)
    {
        int level;
        try
        {
            level = Convert.ToInt32(e.NewEvent["Brightness"]);
        }
        catch (ManagementException)
        {
            return;
        }
        _ui.BeginInvoke(() =>
        {
            var ours = DateTime.UtcNow - _lastSet < OwnEcho;
            if (!ours) Level = level;
            Changed?.Invoke(Level, !ours);
        });
    }
}
