using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using PCustom.App.Diagnostics;

namespace PCustom.App.Interop;

/// <summary>
/// Keeps PCustom's always-on-top windows (dock, edge strip, clock, launcher, search, dialogs...) above other
/// programs. WPF sets the topmost flag once, but another topmost window, or a program that resets the flag,
/// can end up covering them. Shortly after every change of foreground window, and once a second, any of ours
/// that another program's window covers is raised again, without taking the focus. Windows in the shell's own
/// bands (Start, Alt+Tab, notifications) stay above whatever is done here, and a menu or tooltip of another
/// program is left on top while it is open.
/// </summary>
internal static class StayOnTop
{
    private const uint EventSystemForeground = 0x0003;
    private const uint WinEventOutOfContext = 0x0000;
    private const uint GwHwndPrev = 3;
    private const int DwmwaCloaked = 14;
    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002;
    private const long WsPopup = 0x80000000L, WsCaption = 0x00C00000L;
    private const int GwlStyle = -16;
    private static readonly IntPtr Topmost = new(-1);
    private static readonly uint Self = (uint)Environment.ProcessId;

    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    private static readonly WinEventProc Proc = OnForeground;
    private static DispatcherTimer? _timer;
    private static IntPtr _hook;
    private static bool _queued;
    private static string? _lastCulprit;

    public static void Start()
    {
        if (_timer is not null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Check();
        _timer.Start();
        _hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, Proc, 0, 0, WinEventOutOfContext);
    }

    public static void Stop()
    {
        _timer?.Stop();
        _timer = null;
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }

    // The new foreground window often raises itself (or a popup) right after the event: look a moment later.
    private static void OnForeground(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (_queued) return;
        _queued = true;
        var later = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
        later.Tick += (_, _) =>
        {
            later.Stop();
            _queued = false;
            Check();
        };
        later.Start();
    }

    private static void Check()
    {
        try
        {
            var ours = Ours();
            if (ours.Count == 0) return;
            var foregroundProcess = ProcessOf(Native.GetForegroundWindow());
            IntPtr? coveredBy = null;
            foreach (var h in ours)
                if (CoveredBy(h, foregroundProcess) is { } by)
                {
                    coveredBy = by;
                    break;
                }
            if (coveredBy is null) return;
            // Bottom first, so ours keep their order among themselves (a flyout stays above its dock).
            for (var i = ours.Count - 1; i >= 0; i--)
                Native.SetWindowPos(ours[i], Topmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
            // Once per culprit: the same overlay can cover us every second.
            var culprit = Describe(coveredBy.Value);
            if (culprit != _lastCulprit) Log.Info($"ontop: raised {ours.Count} window(s) over {culprit}");
            _lastCulprit = culprit;
        }
        catch (Exception ex)
        {
            Log.Error("ontop", ex);
        }
    }

    /// <summary>Our visible topmost windows, top of the z-order first.</summary>
    private static List<IntPtr> Ours()
    {
        var set = new HashSet<IntPtr>();
        foreach (Window w in Application.Current.Windows)
        {
            if (!w.Topmost || !w.IsVisible) continue;
            var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            if (h != IntPtr.Zero && Native.IsWindowVisible(h) && !Native.IsIconic(h)) set.Add(h);
        }
        var ordered = new List<IntPtr>(set.Count);
        if (set.Count == 0) return ordered;
        // Walk down from the topmost of them: GetWindow(GW_HWNDPREV) from each finds what is above.
        var all = new List<(IntPtr H, int Depth)>();
        foreach (var h in set)
        {
            var depth = 0;
            for (var p = GetWindow(h, GwHwndPrev); p != IntPtr.Zero && depth < 4000; p = GetWindow(p, GwHwndPrev)) depth++;
            all.Add((h, depth));
        }
        ordered.AddRange(all.OrderBy(a => a.Depth).Select(a => a.H));
        return ordered;
    }

    /// <summary>A window of another program above <paramref name="ours"/> that overlaps it, if any.</summary>
    private static IntPtr? CoveredBy(IntPtr ours, uint foregroundProcess)
    {
        if (!Bounds(ours, out var mine)) return null;
        var steps = 0;
        for (var p = GetWindow(ours, GwHwndPrev); p != IntPtr.Zero && steps < 4000; p = GetWindow(p, GwHwndPrev), steps++)
        {
            if (!Native.IsWindowVisible(p) || Native.IsIconic(p) || Cloaked(p)) continue;
            var process = ProcessOf(p);
            if (process == Self || process == 0) continue;
            if (Transient(p, process, foregroundProcess)) continue;
            if (!Bounds(p, out var other)) continue;
            if (other.Left < mine.Right && mine.Left < other.Right && other.Top < mine.Bottom && mine.Top < other.Bottom) return p;
        }
        return null;
    }

    // Menus and tooltips (anyone's), the shell's Alt+Tab, Snap Assist and system overlays (ordinary topmost
    // windows that would otherwise be covered), and caption-less popups of the program in use.
    private static bool Transient(IntPtr hwnd, uint process, uint foregroundProcess)
    {
        var cls = ClassOf(hwnd);
        if (cls is "#32768" or "tooltips_class32" or "SysShadow" or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow") return true;
        if (process != foregroundProcess) return false;
        var style = (long)Native.GetWindowLongPtr(hwnd, GwlStyle);
        return (style & WsPopup) != 0 && (style & WsCaption) != WsCaption;
    }

    private static bool Bounds(IntPtr hwnd, out Native.RECT r)
    {
        if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf<Native.RECT>()) != 0
            && !Native.GetWindowRect(hwnd, out r)) return false;
        return r.Right > r.Left && r.Bottom > r.Top;
    }

    private static bool Cloaked(IntPtr hwnd) => DwmGetWindowAttribute(hwnd, DwmwaCloaked, out var c, sizeof(int)) == 0 && c != 0;

    private static uint ProcessOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return 0;
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }

    private static string ClassOf(IntPtr hwnd)
    {
        var b = new StringBuilder(64);
        Native.GetClassName(hwnd, b, b.Capacity);
        return b.ToString();
    }

    private static string Describe(IntPtr hwnd)
    {
        var process = ProcessOf(hwnd);
        string name;
        try { name = System.Diagnostics.Process.GetProcessById((int)process).ProcessName; }
        catch (ArgumentException) { name = "?"; }
        return $"{ClassOf(hwnd)} ({name})";
    }
}
