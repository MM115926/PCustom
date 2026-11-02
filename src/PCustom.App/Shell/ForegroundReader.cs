using System.Runtime.InteropServices;
using System.Text;
using PCustom.App.Interop;
using PCustom.Core.Shell;

namespace PCustom.App.Shell;

/// <summary>Reads the foreground window for <see cref="FullscreenPolicy"/>; shared by the edge widget and the dock.</summary>
internal static class ForegroundReader
{
    public static ForegroundInfo? Read()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return null;
        var cls = new StringBuilder(256);
        Native.GetClassName(fg, cls, cls.Capacity);
        Native.GetWindowThreadProcessId(fg, out var pid);
        // Extended frame bounds exclude the invisible resize borders that GetWindowRect includes.
        if (Native.DwmGetWindowAttribute(fg, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out var r,
                Marshal.SizeOf<Native.RECT>()) != 0)
        {
            Native.GetWindowRect(fg, out r);
        }
        var style = (long)Native.GetWindowLongPtr(fg, TaskbarNative.GWL_STYLE);
        return new ForegroundInfo(cls.ToString(), pid == Environment.ProcessId, Native.IsWindowVisible(fg),
            Native.IsIconic(fg), new PixelRect(r.Left, r.Top, r.Right, r.Bottom))
        {
            IsMaximized = TaskbarNative.IsZoomed(fg),
            HasCaption = (style & TaskbarNative.WS_CAPTION) == TaskbarNative.WS_CAPTION,
        };
    }

    /// <summary>Monitor rectangle and work area (physical pixels) of the primary monitor.</summary>
    public static (PixelRect Monitor, PixelRect WorkArea) Primary() =>
        Of(TaskbarNative.MonitorFromPoint(default, TaskbarNative.MONITOR_DEFAULTTOPRIMARY));

    /// <summary>Monitor rectangle and work area (physical pixels) of a monitor handle.</summary>
    public static (PixelRect Monitor, PixelRect WorkArea) Of(IntPtr monitor)
    {
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(monitor, ref info);
        var m = info.rcMonitor;
        var w = info.rcWork;
        return (new PixelRect(m.Left, m.Top, m.Right, m.Bottom), new PixelRect(w.Left, w.Top, w.Right, w.Bottom));
    }

    public static string Describe(ForegroundInfo? foreground) =>
        // Class names only, never titles: titles can carry message or document contents.
        foreground is { } f
            ? $"fg class={f.ClassName} own={f.IsOwnWindow} visible={f.IsVisible} minimized={f.IsMinimized} " +
              $"maximized={f.IsMaximized} caption={f.HasCaption} bounds={f.Bounds.Left},{f.Bounds.Top}-{f.Bounds.Right},{f.Bounds.Bottom}"
            : "fg none";
}
