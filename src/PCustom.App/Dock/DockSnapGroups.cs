using System.Runtime.InteropServices;
using ManagedShell.WindowsTasks;
using PCustom.App.Interop;
using PCustom.Core.Dock;
using PCustom.Core.Shell;

namespace PCustom.App.Dock;

/// <summary>
/// Which of the dock's windows are laid out together on a screen (see <see cref="SnapGroups"/>). A set is
/// remembered while its windows are minimized, since a minimized window has no place on the screen to tell
/// it by; it is forgotten once one of them is seen elsewhere, or closed.
/// </summary>
internal sealed class DockSnapGroups
{
    /// <summary>A remembered set: its windows top first, each with its frame, and the monitor's work area.</summary>
    public sealed record Group(IReadOnlyList<(nint Handle, PixelRect Frame)> Members, PixelRect Work);

    private readonly Dictionary<nint, Group> _groups = new();

    /// <summary>Looks at where the windows are now and updates the remembered sets.</summary>
    public void Scan(IReadOnlyCollection<ApplicationWindow> windows)
    {
        var present = windows.Select(w => (nint)w.Handle).ToHashSet();
        foreach (var gone in _groups.Where(g => g.Value.Members.Any(m => !present.Contains(m.Handle))).Select(g => g.Key).ToList())
            _groups.Remove(gone);

        var z = ZOrder();
        var shown = new List<(nint Handle, PixelRect Frame, IntPtr Monitor)>();
        foreach (var w in windows)
        {
            var h = (nint)w.Handle;
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || Cloaked(h) || !Frame(h, out var frame)) continue;
            shown.Add((h, frame, Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST)));
        }
        shown.Sort((a, b) => z.GetValueOrDefault(a.Handle, int.MaxValue).CompareTo(z.GetValueOrDefault(b.Handle, int.MaxValue)));

        foreach (var onMonitor in shown.GroupBy(s => s.Monitor))
        {
            var work = WorkArea(onMonitor.Key);
            var list = onMonitor.Select(s => (s.Handle, s.Frame)).ToList();
            var placed = new HashSet<nint>();
            foreach (var (h, _) in list)
            {
                if (placed.Contains(h)) continue;
                if (SnapGroups.GroupOf(h, work, list) is { } members)
                {
                    var group = new Group(members.Select(m => (m, list.First(l => l.Handle == m).Frame)).ToList(), work);
                    foreach (var m in members)
                    {
                        Forget(m);
                        _groups[m] = group;
                        placed.Add(m);
                    }
                }
                else if (_groups.TryGetValue(h, out var old) && old.Members.First(m => m.Handle == h).Frame != list.First(l => l.Handle == h).Frame)
                {
                    // Moved out of its set: the set is gone for all of them.
                    Forget(h);
                }
            }
        }
    }

    /// <summary>The set the window belongs to, if any.</summary>
    public Group? For(nint handle) => _groups.GetValueOrDefault(handle);

    private void Forget(nint handle)
    {
        if (!_groups.TryGetValue(handle, out var group)) return;
        foreach (var m in group.Members) _groups.Remove(m.Handle);
    }

    private static Dictionary<nint, int> ZOrder()
    {
        var order = new Dictionary<nint, int>();
        EnumWindows((h, _) =>
        {
            order[h] = order.Count;
            return true;
        }, IntPtr.Zero);
        return order;
    }

    private static PixelRect WorkArea(IntPtr monitor)
    {
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(monitor, ref info);
        var w = info.rcWork;
        return new PixelRect(w.Left, w.Top, w.Right, w.Bottom);
    }

    private static bool Frame(nint h, out PixelRect frame)
    {
        if (Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<Native.RECT>()) != 0
            && !Native.GetWindowRect(h, out r))
        {
            frame = default;
            return false;
        }
        frame = new PixelRect(r.Left, r.Top, r.Right, r.Bottom);
        return r.Right > r.Left && r.Bottom > r.Top;
    }

    private static bool Cloaked(nint h) => DwmGetWindowAttribute(h, 14, out var c, sizeof(int)) == 0 && c != 0;

    private delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
