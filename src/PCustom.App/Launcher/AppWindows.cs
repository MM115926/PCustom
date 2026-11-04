using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Dock;
using PCustom.Core.Settings;

namespace PCustom.App.Launcher;

/// <summary>Finds an app's open window, so the launcher brings it back instead of starting another copy.</summary>
internal static class AppWindows
{
    private const int SW_RESTORE = 9;
    private const uint GW_OWNER = 4;
    private const int DWMWA_CLOAKED = 14;

    /// <summary>The app's top-most window as Windows stacks them (the one used last), or zero.</summary>
    public static IntPtr Find(PinKind kind, string target)
    {
        var found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (!IsAppWindow(hwnd) || !Matches(hwnd, kind, target)) return true;
            found = hwnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Every window the taskbar would show, minimized ones included.</summary>
    public static List<IntPtr> Open()
    {
        var list = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (IsAppWindow(hwnd)) list.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>
    /// Restores and raises the window. The foreground lock may refuse when the request did not come
    /// from a click on this process (a key caught by the hook); SwitchToThisWindow is the fallback.
    /// </summary>
    public static void Activate(IntPtr hwnd)
    {
        if (Native.IsIconic(hwnd)) TaskbarNative.ShowWindow(hwnd, SW_RESTORE);
        TaskbarNative.SetForegroundWindow(hwnd);
        var check = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        check.Tick += (_, _) =>
        {
            check.Stop();
            if (Native.GetForegroundWindow() == hwnd) return;
            Log.Info("launcher: activation refused, using SwitchToThisWindow");
            TaskbarNative.SwitchToThisWindow(hwnd, true);
        };
        check.Start();
    }

    public static string? ExePath(uint pid)
    {
        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(process, 0, buffer, ref size) ? buffer.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    // What the taskbar would show: visible, unowned, not a tool window, not cloaked (another desktop).
    private static bool IsAppWindow(IntPtr hwnd)
    {
        if (!Native.IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return false;
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return false;
        return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    // Same identity the history records: the AppUserModelID for app-id entries, the executable otherwise.
    private static bool Matches(IntPtr hwnd, PinKind kind, string target)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId) return false;
        var exe = ExePath(pid);
        if (kind == PinKind.Shortcut) return string.Equals(exe, target, StringComparison.OrdinalIgnoreCase);
        var appId = TaskbarGrouping.EffectiveAppId(ShellHelper.GetAppUserModelIdForHandle(hwnd), exe);
        return string.Equals(appId, target, StringComparison.OrdinalIgnoreCase);
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
