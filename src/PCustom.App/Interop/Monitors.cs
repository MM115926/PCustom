using System.Runtime.InteropServices;
using PCustom.Core.Shell;

namespace PCustom.App.Interop;

internal static class Monitors
{
    /// <summary>
    /// Every connected monitor with its work area in physical pixels and its effective DPI scale.
    /// Requires per-monitor DPI awareness (app.manifest), otherwise the rectangles are virtualized.
    /// </summary>
    /// <summary>Every connected monitor's handle, primary first. Handles change when displays change.</summary>
    public static IReadOnlyList<(IntPtr Handle, bool IsPrimary)> Handles()
    {
        var result = new List<(IntPtr, bool)>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (Native.GetMonitorInfoEx(monitor, ref info))
                result.Add((monitor, (info.dwFlags & Native.MONITORINFOF_PRIMARY) != 0));
            return true;
        }, IntPtr.Zero);
        return result.OrderByDescending(m => m.Item2).ToList();
    }

    public static IReadOnlyList<MonitorArea> Enumerate()
    {
        var result = new List<MonitorArea>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (!Native.GetMonitorInfoEx(monitor, ref info)) return true;
            var scale = Native.GetDpiForMonitor(monitor, Native.MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 && dpi > 0
                ? dpi / 96.0
                : 1.0;
            var w = info.rcWork;
            result.Add(new MonitorArea(info.szDevice, (info.dwFlags & Native.MONITORINFOF_PRIMARY) != 0,
                new PixelRect(w.Left, w.Top, w.Right, w.Bottom), scale));
            return true;
        }, IntPtr.Zero);
        return result;
    }
}
