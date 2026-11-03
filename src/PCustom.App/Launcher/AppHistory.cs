using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.ShellFolders;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Dock;
using PCustom.Core.Launcher;
using PCustom.Core.Settings;

namespace PCustom.App.Launcher;

/// <summary>
/// Records the apps brought to the foreground into <see cref="LauncherSettings.RecentApps"/>, with the
/// time each one spends in front while someone is at the PC. Windows keeps no clean list of opened
/// apps, so the history starts the first time PCustom runs with it.
/// </summary>
internal sealed class AppHistory : IDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(10);
    // Time in front changes every second; it is saved now and then, not on every tick.
    private static readonly TimeSpan UsageSaveDelay = TimeSpan.FromMinutes(5);
    // No input for this long means nobody is looking, unless something runs full screen (a film, a game).
    private static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(5);
    // A longer gap between ticks is sleep or a stall, not use.
    private static readonly TimeSpan MaxTick = TimeSpan.FromSeconds(5);

    // Shell surfaces and helpers that take the foreground but are not apps someone opened.
    private static readonly HashSet<string> IgnoredExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "SearchHost.exe", "StartMenuExperienceHost.exe", "ShellExperienceHost.exe", "ShellHost.exe",
        "LockApp.exe", "TextInputHost.exe", "PCustom.App.exe", "rundll32.exe", "consent.exe",
        "PickerHost.exe", "OpenWith.exe", "dwm.exe", "LogonUI.exe", "Widgets.exe", "WidgetBoard.exe",
    };

    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "XamlExplorerHostIslandWindow",
        "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow",
    };

    private readonly LauncherSettings _settings;
    private readonly Action _save;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    // Resolved identity per AppUserModelID or exe path, so the shell is asked once per app.
    private readonly Dictionary<string, (PinKind Kind, string Target, string Name)?> _resolved =
        new(StringComparer.OrdinalIgnoreCase);
    private IntPtr _last;
    private (PinKind Kind, string Target, string Name)? _current;
    private DateTime _lastTick = DateTime.UtcNow;
    private DateTime? _dirtySince;
    private DateTime? _usageDirtySince;

    public AppHistory(LauncherSettings settings, Action save)
    {
        _settings = settings;
        _save = save;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    /// <summary>Raised when the list changed (the open menu re-renders).</summary>
    public event Action? Changed;

    public void MarkDirty()
    {
        _dirtySince ??= DateTime.UtcNow;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _timer.Stop();
        if (_dirtySince is not null || _usageDirtySince is not null) _save();
    }

    private void Tick()
    {
        var utc = DateTime.UtcNow;
        var elapsed = utc - _lastTick;
        _lastTick = utc;
        if ((_dirtySince is { } since && utc - since > SaveDelay)
            || (_usageDirtySince is { } usage && utc - usage > UsageSaveDelay))
        {
            _dirtySince = null;
            _usageDirtySince = null;
            _save();
        }

        try
        {
            var hwnd = Native.GetForegroundWindow();
            if (hwnd != _last)
            {
                _last = hwnd;
                _current = null;
                if (hwnd != IntPtr.Zero) _current = Identify(hwnd);
            }
            if (_current is not { } a) return;
            var now = DateTimeOffset.Now;
            if (RecentAppList.Touch(_settings.RecentApps, a.Kind, a.Target, a.Name, now, out var app)) MarkDirty();
            if (elapsed > TimeSpan.Zero && elapsed <= MaxTick && SomeoneIsThere())
            {
                AppUsage.Accrue(app, elapsed, now);
                _usageDirtySince ??= utc;
            }
        }
        catch (Exception ex)
        {
            // One unreadable window (elevated, closing, odd shell item) must not stop the history.
            Log.Error("app history", ex);
        }
    }

    private static bool SomeoneIsThere()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return true;
        var idle = TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime));
        if (idle < IdleAfter) return true;
        // 2: a full-screen app, 3: full-screen Direct3D, 4: presentation mode.
        return Native.SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;
    }

    private (PinKind Kind, string Target, string Name)? Identify(IntPtr hwnd)
    {
        if (!Native.IsWindowVisible(hwnd)) return null;
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return null;
        var cls = new StringBuilder(256);
        Native.GetClassName(hwnd, cls, cls.Capacity);
        if (IgnoredClasses.Contains(cls.ToString())) return null;
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId) return null;
        var exe = ExePath(pid);
        if (exe is null || IgnoredExes.Contains(Path.GetFileName(exe))) return null;

        var appId = TaskbarGrouping.EffectiveAppId(ShellHelper.GetAppUserModelIdForHandle(hwnd), exe);
        var key = string.IsNullOrWhiteSpace(appId) ? exe : appId;
        if (_resolved.TryGetValue(key, out var cached)) return cached;
        var resolved = Resolve(appId, exe);
        _resolved[key] = resolved;
        return resolved;
    }

    // An app id that the Start menu knows (packaged apps, Chrome and the apps installed from it)
    // launches the right app or profile; anything else is launched by its executable.
    private static (PinKind, string, string)? Resolve(string? appId, string exe)
    {
        if (!string.IsNullOrWhiteSpace(appId))
        {
            using var item = new ShellItem(@"shell:AppsFolder\" + appId);
            var name = item.DisplayName;
            if (!string.IsNullOrWhiteSpace(name) && !name.Contains('!') && !name.Contains('\\'))
                return (PinKind.AppId, appId, name);
        }
        // Packaged apps cannot be started from their executable, nor can UWP apps from their frame host.
        if (exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(exe).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var description = FileVersionInfo.GetVersionInfo(exe).FileDescription;
        return (PinKind.Shortcut, exe,
            string.IsNullOrWhiteSpace(description) ? Path.GetFileNameWithoutExtension(exe) : description.Trim());
    }

    private static string? ExePath(uint pid)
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

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
