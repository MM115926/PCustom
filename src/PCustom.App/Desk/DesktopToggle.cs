using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using PCustom.App.Diagnostics;

namespace PCustom.App.Desk;

/// <summary>
/// A double click on an empty spot of the desktop hides its icons, the boxes and the notes; another
/// one shows them again. A low-level mouse hook spots the double click (Explorer's desktop does not
/// tell anyone); UI Automation then says whether an icon was under the pointer.
/// </summary>
internal sealed class DesktopToggle
{
    private const int WhMouseLl = 14;
    private const int WmLButtonDown = 0x0201;
    private const int WmCommand = 0x0111;
    // Explorer's own "Show desktop icons" command (the desktop menu's View > Show desktop icons).
    private const int ToggleIconsCommand = 0x7402;
    private const int SmCxDoubleClk = 36;
    private const int SmCyDoubleClk = 37;

    private readonly DeskHost _host;
    private readonly HookProc _proc;
    private IntPtr _hook;
    private uint _lastTime;
    private POINT _lastPoint;
    private bool _checking;

    public DesktopToggle(DeskHost host)
    {
        _host = host;
        _proc = OnMouse;
    }

    public void Apply(bool on)
    {
        if (on && _hook == IntPtr.Zero)
        {
            using var module = Process.GetCurrentProcess().MainModule;
            _hook = SetWindowsHookEx(WhMouseLl, _proc, GetModuleHandle(module?.ModuleName), 0);
            if (_hook == IntPtr.Zero) Log.Info($"desk: mouse hook failed ({Marshal.GetLastWin32Error()})");
        }
        else if (!on) Stop();
    }

    public void Stop()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    /// <summary>Shows or hides the desktop icons the way Explorer's own menu does.</summary>
    public static void SetIconsVisible(bool visible)
    {
        var view = DefView();
        if (view == IntPtr.Zero) return;
        var list = FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
        if (list != IntPtr.Zero && IsWindowVisible(list) == visible) return;
        SendMessage(view, WmCommand, (IntPtr)ToggleIconsCommand, IntPtr.Zero);
    }

    // Kept short: Windows drops a low-level hook that keeps the mouse waiting.
    private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && message == WmLButtonDown)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data);
            var quick = info.time - _lastTime <= GetDoubleClickTime();
            var near = Math.Abs(info.pt.X - _lastPoint.X) <= GetSystemMetrics(SmCxDoubleClk)
                       && Math.Abs(info.pt.Y - _lastPoint.Y) <= GetSystemMetrics(SmCyDoubleClk);
            if (quick && near && !_checking && IsDesktop(info.pt))
            {
                _checking = true;
                _lastTime = 0;
                var point = info.pt;
                Application.Current?.Dispatcher.InvokeAsync(() => Check(point));
            }
            else
            {
                _lastTime = info.time;
                _lastPoint = info.pt;
            }
        }
        return CallNextHookEx(_hook, code, message, data);
    }

    private async void Check(POINT point)
    {
        try
        {
            var iconsShown = IconsShown();
            var onIcon = iconsShown && await Task.Run(() => OverIcon(point));
            if (!onIcon) _host.SetHidden(!_host.Desk.Hidden);
        }
        finally
        {
            _checking = false;
        }
    }

    private static bool OverIcon(POINT point)
    {
        try
        {
            var element = AutomationElement.FromPoint(new Point(point.X, point.Y));
            for (var e = element; e is not null; e = TreeWalker.RawViewWalker.GetParent(e))
            {
                var type = e.Current.ControlType;
                if (type == ControlType.ListItem) return true;
                if (type == ControlType.List || type == ControlType.Pane) return false;
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            return true;
        }
        return false;
    }

    private static bool IconsShown()
    {
        var view = DefView();
        var list = view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
        return list != IntPtr.Zero && IsWindowVisible(list);
    }

    // The window under the pointer is the desktop itself (its icon list, or the wallpaper behind it).
    private static bool IsDesktop(POINT point)
    {
        var hwnd = WindowFromPoint(point);
        if (hwnd == IntPtr.Zero) return false;
        var name = ClassOf(hwnd);
        if (name == "SysListView32") return ClassOf(GetParent(hwnd)) == "SHELLDLL_DefView";
        return name is "SHELLDLL_DefView" or "WorkerW" or "Progman";
    }

    private static string ClassOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "";
        var b = new StringBuilder(64);
        GetClassName(hwnd, b, b.Capacity);
        return b.ToString();
    }

    // The desktop's view: under Progman, or under a WorkerW when a wallpaper slideshow has moved it.
    private static IntPtr DefView()
    {
        var progman = FindWindow("Progman", null);
        var view = progman == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        var worker = IntPtr.Zero;
        while (view == IntPtr.Zero && (worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            view = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
        return view;
    }

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr extra; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l);
}
