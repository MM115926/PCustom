using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Shell;

/// <summary>
/// Places free-floating windows (launcher square, clock) at a saved spot. The spot is the window
/// center as fractions of a monitor's work area, so it survives resolution and scale changes.
/// </summary>
internal static class FloatingPlacement
{
    private const uint SwpNoSize = 0x0001;

    /// <summary>
    /// Centers the window on the spot, keeping the part given by <paramref name="keepInside"/>
    /// (half width and half height in px, for the monitor's scale) inside the work area.
    /// </summary>
    public static void Place(IntPtr hwnd, IFloatingSpot spot, Func<double, (int HalfWidth, int HalfHeight)> keepInside)
    {
        if (hwnd == IntPtr.Zero) return;
        var monitors = Monitors.Enumerate();
        if (monitors.Count == 0) return;
        var m = EdgePlacement.ResolveMonitor(spot.Monitor, monitors);
        var wa = m.WorkArea;
        Native.GetWindowRect(hwnd, out var r);
        var (hw, hh) = keepInside(m.Scale);
        hw = Math.Min(hw, (wa.Right - wa.Left) / 2);
        hh = Math.Min(hh, (wa.Bottom - wa.Top) / 2);
        var cx = Math.Clamp(wa.Left + (int)Math.Round(spot.X * (wa.Right - wa.Left)), wa.Left + hw, wa.Right - hw);
        var cy = Math.Clamp(wa.Top + (int)Math.Round(spot.Y * (wa.Bottom - wa.Top)), wa.Top + hh, wa.Bottom - hh);
        MoveTo(hwnd, cx - (r.Right - r.Left) / 2, cy - (r.Bottom - r.Top) / 2);
    }

    /// <summary>Stores the window's current center into the spot (the monitor holding the center).</summary>
    public static void SaveCenter(IntPtr hwnd, IFloatingSpot spot, string what)
    {
        Native.GetWindowRect(hwnd, out var r);
        var cx = (r.Left + r.Right) / 2;
        var cy = (r.Top + r.Bottom) / 2;
        var monitors = Monitors.Enumerate();
        if (monitors.Count == 0) return;
        var m = monitors.FirstOrDefault(a => cx >= a.WorkArea.Left && cx < a.WorkArea.Right
                                             && cy >= a.WorkArea.Top && cy < a.WorkArea.Bottom)
            ?? EdgePlacement.ResolveMonitor(null, monitors);
        var wa = m.WorkArea;
        spot.Monitor = m.DeviceName;
        spot.X = Math.Clamp((cx - wa.Left) / (double)Math.Max(1, wa.Right - wa.Left), 0, 1);
        spot.Y = Math.Clamp((cy - wa.Top) / (double)Math.Max(1, wa.Bottom - wa.Top), 0, 1);
        Log.Info(FormattableString.Invariant($"{what} placed on {m.DeviceName} x={spot.X:F3} y={spot.Y:F3}"));
    }

    public static void MoveTo(IntPtr hwnd, int left, int top) =>
        Native.SetWindowPos(hwnd, IntPtr.Zero, left, top, 0, 0,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | SwpNoSize);
}
