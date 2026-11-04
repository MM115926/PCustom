using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using PCustom.App.Diagnostics;

namespace PCustom.App.Osd;

/// <summary>
/// Keeps Windows' own volume flyout out of sight while PCustom shows its indicator. Windows has no
/// setting for it: like HideVolumeOSD and FluentFlyout, the XAML island that hosts it is made
/// click-through, moved off screen and minimized, and put back as it was when PCustom stops.
/// While it is hidden a guard file records it, so the watchdog (or the next start) can put it back
/// after PCustom was killed.
/// </summary>
internal static class NativeVolumeFlyout
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const int SW_SHOWNOACTIVATE = 4;
    private const int SW_SHOWMINNOACTIVE = 7;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    private static readonly object Gate = new();
    private static readonly string GuardPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCustom", "system-flyout.guard");
    private static IntPtr _island;
    private static int _originalExStyle;
    private static bool _loggedCandidates;

    public static bool Hidden
    {
        get { lock (Gate) return _island != IntPtr.Zero; }
    }

    /// <summary>
    /// Hides the flyout again (Windows shows it on every volume key); false while it cannot be found
    /// (it is only recognised while it shows).
    /// </summary>
    public static bool Hide()
    {
        lock (Gate)
        {
            if (_island != IntPtr.Zero && IsWindow(_island))
            {
                Tuck(_island, _originalExStyle);
                return true;
            }
            _island = IntPtr.Zero;
            var found = Find();
            if (found == IntPtr.Zero) return false;
            _island = found;
            _originalExStyle = GetWindowLong(found, GWL_EXSTYLE);
            WriteGuard(found, _originalExStyle);
            Tuck(found, _originalExStyle);
            Log.Info("osd: Windows volume flyout hidden");
            return true;
        }
    }

    /// <summary>Once, when the flyout was not recognised: what the shell's islands looked like.</summary>
    public static void LogCandidates()
    {
        lock (Gate)
        {
            if (_loggedCandidates) return;
            _loggedCandidates = true;
            var island = IntPtr.Zero;
            var lines = new List<string>();
            while ((island = FindWindowEx(IntPtr.Zero, island, "XamlExplorerHostIslandWindow", null)) != IntPtr.Zero)
            {
                GetWindowRect(island, out var r);
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                GetMonitorInfo(MonitorFromRect(ref r, MONITOR_DEFAULTTONEAREST), ref info);
                var m = info.rcMonitor;
                var bridge = FindWindowEx(island, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", "DesktopWindowXamlSource");
                var input = bridge == IntPtr.Zero ? IntPtr.Zero
                    : FindWindowEx(bridge, IntPtr.Zero, "Windows.UI.Input.InputSite.WindowClass", null);
                var ir = default(RECT);
                if (input != IntPtr.Zero) GetWindowRect(input, out ir);
                lines.Add($"visible={IsWindowVisible(island)} rect={r.Left},{r.Top}-{r.Right},{r.Bottom} monitor={m.Left},{m.Top}-{m.Right},{m.Bottom} bridge={bridge != IntPtr.Zero} input={input != IntPtr.Zero} inputRect={ir.Left},{ir.Top}-{ir.Right},{ir.Bottom}");
            }
            Log.Info($"osd: Windows volume flyout not recognised; islands: {string.Join(" | ", lines)}");
        }
    }

    /// <summary>Puts the flyout back (PCustom closing, crashing or the session ending).</summary>
    public static void Restore()
    {
        lock (Gate)
        {
            if (_island == IntPtr.Zero) return;
            Untuck(_island, _originalExStyle);
            _island = IntPtr.Zero;
            DeleteGuard();
        }
    }

    /// <summary>
    /// Puts the flyout back from the guard a killed PCustom left behind (the watchdog after the main
    /// process died, or the next start).
    /// </summary>
    public static void RestoreFromGuard()
    {
        lock (Gate)
        {
            string[] parts;
            try
            {
                if (!File.Exists(GuardPath)) return;
                parts = File.ReadAllText(GuardPath).Split(' ');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("osd: read flyout guard", ex);
                return;
            }
            if (parts.Length == 2 && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hwnd)
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var style))
            {
                Untuck((IntPtr)hwnd, style);
            }
            DeleteGuard();
        }
    }

    private static void Untuck(IntPtr island, int originalExStyle)
    {
        // Explorer restarted since: the old handle is gone and the new flyout was never touched.
        if (!IsWindow(island)) return;
        SetWindowLong(island, GWL_EXSTYLE, originalExStyle);
        SetWindowPos(island, IntPtr.Zero, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        ShowWindow(island, SW_SHOWNOACTIVATE);
        Log.Info("osd: Windows volume flyout restored");
    }

    private static void WriteGuard(IntPtr island, int originalExStyle)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GuardPath)!);
            File.WriteAllText(GuardPath, string.Create(CultureInfo.InvariantCulture, $"{island.ToInt64()} {originalExStyle}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("osd: write flyout guard", ex);
        }
    }

    private static void DeleteGuard()
    {
        try
        {
            File.Delete(GuardPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("osd: delete flyout guard", ex);
        }
    }

    private static void Tuck(IntPtr island, int originalExStyle)
    {
        SetWindowLong(island, GWL_EXSTYLE, originalExStyle | WS_EX_LAYERED | WS_EX_TRANSPARENT);
        SetWindowPos(island, IntPtr.Zero, -99999, -99999, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        ShowWindow(island, SW_SHOWMINNOACTIVE);
    }

    // The flyout is one of the shell's XAML islands; the others (Start, search, notifications) share
    // the class, so only a small one at the bottom centre of its monitor is taken for it.
    private static IntPtr Find()
    {
        var island = IntPtr.Zero;
        while ((island = FindWindowEx(IntPtr.Zero, island, "XamlExplorerHostIslandWindow", null)) != IntPtr.Zero)
        {
            // Older builds put the flyout's content in child windows (sized only while it shows); newer
            // ones draw it in the island itself, which then has no children.
            var bridge = FindWindowEx(island, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", "DesktopWindowXamlSource");
            var input = bridge == IntPtr.Zero ? IntPtr.Zero
                : FindWindowEx(bridge, IntPtr.Zero, "Windows.UI.Input.InputSite.WindowClass", null);
            // The input window can also stay 0x0 while the flyout shows: the island's own size counts then.
            if (input == IntPtr.Zero || !GetWindowRect(input, out var r) || Empty(r))
            {
                if (!IsWindowVisible(island) || !GetWindowRect(island, out r) || Empty(r)) continue;
            }
            if (LooksLikeVolumeFlyout(r)) return island;
        }
        return IntPtr.Zero;
    }

    private static bool Empty(RECT r) => r.Right <= r.Left || r.Bottom <= r.Top;

    // The monitor under the flyout itself: the island window can report another monitor while a
    // second screen is connected.
    private static bool LooksLikeVolumeFlyout(RECT r)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromRect(ref r, MONITOR_DEFAULTTONEAREST), ref info)) return false;
        var m = info.rcMonitor;
        var monitorHeight = m.Bottom - m.Top;
        var monitorWidth = m.Right - m.Left;
        var height = r.Bottom - r.Top;
        var width = r.Right - r.Left;
        var centre = (r.Left + r.Right) / 2;
        var middle = (m.Left + m.Right) / 2;
        return height < monitorHeight / 6
               && width < monitorWidth / 2
               && Math.Abs(centre - middle) < monitorWidth / 10
               && r.Bottom > m.Bottom - monitorHeight / 4;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? title);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
}
