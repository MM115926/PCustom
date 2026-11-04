using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PCustom.App.Interop;
using PCustom.Core.Modules;
using PCustom.Core.Sys;

namespace PCustom.App.Modules.PcStats;

/// <summary>
/// CPU, RAM, NVIDIA GPU (usage, temperature, memory) and battery. Sampled only while the panel shows
/// it: polling the GPU of a laptop keeps it from sleeping and costs battery.
/// </summary>
public sealed class PcStatsModule : IWidgetModule
{
    private const double GiB = 1024.0 * 1024 * 1024;
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    private readonly PcStatsView _view = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly NvidiaGpu _gpu = new();
    private bool _started;
    private (ulong Idle, ulong Kernel, ulong User)? _lastCpu;

    public PcStatsModule()
    {
        _timer.Tick += (_, _) => Sample();
        _view.IsVisibleChanged += (_, _) => UpdateTimer();
        _view.Section.ExpandedChanged += (_, _) => UpdateTimer();
    }

    public string Id => "pcstats";
    public string DisplayName => "Equipo (CPU, RAM, GPU)";
    public Color Accent => Color.FromRgb(0x4F, 0xC3, 0xF7);
    public FrameworkElement View => _view;
    public bool HasPending => false;

    // Never pending: the edge strip does not light up for this module.
#pragma warning disable CS0067
    public event EventHandler? PendingChanged;
    public event EventHandler? Pulse;
#pragma warning restore CS0067

    public void Start()
    {
        _started = true;
        UpdateTimer();
    }

    public void Stop()
    {
        _started = false;
        UpdateTimer();
        _gpu.Dispose();
    }

    private void UpdateTimer()
    {
        var on = _started && _view.IsVisible && _view.Section.IsExpanded;
        if (on == _timer.IsEnabled) return;
        _timer.IsEnabled = on;
        _lastCpu = null;
        if (on) Sample();
    }

    private void Sample()
    {
        SampleCpu();
        SampleRam();
        SampleGpu();
        SampleBattery();
    }

    private void SampleCpu()
    {
        if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) return;
        var now = (idle.Value, kernel.Value, user.Value);
        if (_lastCpu is { } last)
        {
            var usage = CpuMath.Usage(last.Idle, last.Kernel, last.User, now.Item1, now.Item2, now.Item3);
            _view.CpuBar.Value = usage * 100;
            _view.CpuText.Text = $"{usage * 100:0} %";
        }
        else
        {
            _view.CpuText.Text = "…";
        }
        _lastCpu = now;
    }

    private void SampleRam()
    {
        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (!Native.GlobalMemoryStatusEx(ref m) || m.ullTotalPhys == 0) return;
        var used = m.ullTotalPhys - m.ullAvailPhys;
        _view.RamBar.Value = 100.0 * used / m.ullTotalPhys;
        _view.RamText.Text = string.Format(Es, "{0:0.0} / {1:0} GB", used / GiB, m.ullTotalPhys / GiB);
    }

    private void SampleGpu()
    {
        var r = _gpu.Read();
        _view.GpuRow.Visibility = r is null ? Visibility.Collapsed : Visibility.Visible;
        _view.VramRow.Visibility = r is { MemoryTotal: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        if (r is not { } g) return;
        _view.GpuBar.Value = g.UsagePercent;
        _view.GpuText.Text = g.TemperatureC > 0 ? $"{g.UsagePercent} % · {g.TemperatureC} °C" : $"{g.UsagePercent} %";
        _view.GpuRow.ToolTip = _gpu.Name;
        if (g.MemoryTotal == 0) return;
        _view.VramBar.Value = 100.0 * g.MemoryUsed / g.MemoryTotal;
        _view.VramText.Text = string.Format(Es, "{0:0.0} / {1:0} GB", g.MemoryUsed / GiB, g.MemoryTotal / GiB);
    }

    // BatteryFlag 128: no system battery; 255 percent: unknown.
    private void SampleBattery()
    {
        var ok = Native.GetSystemPowerStatus(out var p) && p.BatteryFlag != 128 && p.BatteryLifePercent <= 100;
        _view.BatteryRow.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        if (!ok) return;
        _view.BatteryBar.Value = p.BatteryLifePercent;
        var plugged = p.ACLineStatus == 1;
        _view.BatteryText.Text = plugged ? $"{p.BatteryLifePercent} % · cargador" : $"{p.BatteryLifePercent} %";
    }
}
