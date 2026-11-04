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
    // Apps open behind are counted every few seconds: enumerating windows each tick is wasted work.
    private static readonly TimeSpan OpenScanEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaxOpenGap = TimeSpan.FromSeconds(30);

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
    private DateTime _lastOpenScan = DateTime.UtcNow;
    private readonly Dictionary<IntPtr, (PinKind Kind, string Target, string Name)?> _openIds = new();

    public AppHistory(LauncherSettings settings, Action save)
    {
        _settings = settings;
        _save = save;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    /// <summary>The week that just ended, once, the first time someone is at the PC in the new one.</summary>
    public static event Action<string, string>? WeekSummary;

    private DateTime _lastSummaryCheck = DateTime.MinValue;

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
        Flush();
    }

    /// <summary>Saves what is pending now (Windows is shutting down).</summary>
    public void Flush()
    {
        if (_dirtySince is null && _usageDirtySince is null) return;
        _dirtySince = null;
        _usageDirtySince = null;
        _save();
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
            var present = SomeoneIsThere();
            var now = DateTimeOffset.Now;
            if (utc - _lastOpenScan >= OpenScanEvery)
            {
                var gap = utc - _lastOpenScan;
                _lastOpenScan = utc;
                if (present && gap <= MaxOpenGap) AccrueOpen(gap, now);
            }
            if (present && utc - _lastSummaryCheck > TimeSpan.FromMinutes(1))
            {
                _lastSummaryCheck = utc;
                if (ScreenTime.TakeWeekSummary(_settings, now) is { } summary)
                {
                    MarkDirty();
                    WeekSummary?.Invoke(summary.Title, summary.Detail);
                }
            }
            if (_current is not { } a) return;
            if (RecentAppList.Touch(_settings.RecentApps, a.Kind, a.Target, a.Name, now, out var app)) MarkDirty();
            if (elapsed > TimeSpan.Zero && elapsed <= MaxTick && present)
            {
                AppUsage.Accrue(app, elapsed, now);
                ScreenTime.Add(_settings, app, elapsed, now);
                _usageDirtySince ??= utc;
            }
        }
        catch (Exception ex)
        {
            // One unreadable window (elevated, closing, odd shell item) must not stop the history.
            Log.Error("app history", ex);
        }
    }

    // Apps with a window open behind the one in front (it counts in full already); several windows
    // of one app count once. Only apps the history knows count: they have been in front at least once.
    private void AccrueOpen(TimeSpan span, DateTimeOffset now)
    {
        var windows = AppWindows.Open();
        foreach (var gone in _openIds.Keys.Where(h => !windows.Contains(h)).ToList()) _openIds.Remove(gone);
        var seen = new HashSet<RecentApp>();
        foreach (var hwnd in windows)
        {
            if (!_openIds.TryGetValue(hwnd, out var id))
            {
                id = Identify(hwnd);
                _openIds[hwnd] = id;
            }
            if (id is not { } a || (_current is { } c && c.Kind == a.Kind
                    && string.Equals(c.Target, a.Target, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (RecentAppList.Find(_settings.RecentApps, a.Kind, a.Target) is { } app && seen.Add(app))
                AppUsage.AccrueOpen(app, span, now);
        }
        if (seen.Count > 0) _usageDirtySince ??= DateTime.UtcNow;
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
        var exe = AppWindows.ExePath(pid);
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

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
}
