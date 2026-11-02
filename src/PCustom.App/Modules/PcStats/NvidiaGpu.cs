using System.Runtime.InteropServices;
using System.Text;
using PCustom.App.Diagnostics;

namespace PCustom.App.Modules.PcStats;

internal readonly record struct GpuReading(uint UsagePercent, uint TemperatureC, ulong MemoryUsed, ulong MemoryTotal);

/// <summary>
/// The first NVIDIA GPU through NVML (nvml.dll, installed with the driver). Absent on machines
/// without an NVIDIA driver; every failure just yields no reading.
/// </summary>
internal sealed class NvidiaGpu : IDisposable
{
    private const int Success = 0;
    private const int TemperatureGpu = 0;

    private IntPtr _device;
    private bool _initialized;
    private bool _failed;

    public string? Name { get; private set; }

    public GpuReading? Read()
    {
        if (_failed) return null;
        try
        {
            if (!_initialized && !Init()) return null;
            if (nvmlDeviceGetUtilizationRates(_device, out var util) != Success) return null;
            nvmlDeviceGetTemperature(_device, TemperatureGpu, out var temp);
            nvmlDeviceGetMemoryInfo(_device, out var memory);
            return new GpuReading(util.Gpu, temp, memory.Used, memory.Total);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _failed = true;
            Log.Info($"gpu: nvml unavailable ({ex.GetType().Name})");
            return null;
        }
    }

    private bool Init()
    {
        if (nvmlInit_v2() != Success || nvmlDeviceGetHandleByIndex_v2(0, out _device) != Success)
        {
            _failed = true;
            Log.Info("gpu: no NVIDIA device");
            return false;
        }
        var name = new StringBuilder(96);
        if (nvmlDeviceGetName(_device, name, (uint)name.Capacity) == Success) Name = name.ToString();
        _initialized = true;
        Log.Info($"gpu: {Name}");
        return true;
    }

    public void Dispose()
    {
        if (!_initialized) return;
        _initialized = false;
        try
        {
            nvmlShutdown();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Init succeeded, so the library was there; nothing to release if it is not now.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Utilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Memory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [DllImport("nvml.dll")]
    private static extern int nvmlInit_v2();

    [DllImport("nvml.dll")]
    private static extern int nvmlShutdown();

    [DllImport("nvml.dll")]
    private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

    [DllImport("nvml.dll", CharSet = CharSet.Ansi)]
    private static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);

    [DllImport("nvml.dll")]
    private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization utilization);

    [DllImport("nvml.dll")]
    private static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint temperature);

    [DllImport("nvml.dll")]
    private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Memory memory);
}
