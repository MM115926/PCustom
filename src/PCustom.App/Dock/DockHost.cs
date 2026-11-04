using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Dock;
using PCustom.Core.Settings;

namespace PCustom.App.Dock;

/// <summary>
/// Starts and stops the dock to match <see cref="DockSettings.Enabled"/>. Start hides the native
/// taskbar before ManagedShell creates its own tray window (so the AppBar messages reach explorer
/// directly); Stop disposes ManagedShell first and only then restores the native taskbar.
/// Any failure while starting stops everything again, which restores the native taskbar.
/// </summary>
internal sealed class DockHost : IDisposable
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly Func<IntPtr> _watchdogWindow;
    private readonly DispatcherTimer _trayTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private TaskbarHider? _hider;
    private ShellServices? _services;
    private PinCatalog? _catalog;
    private readonly List<DockWindow> _windows = new();
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private WinKeyHook? _winKey;
    private IntPtr _explorerTray;
    private IntPtr _ownTray;
    private TrayWindowWatch _trayWatch = new();
    private bool _watchdogStarted;
    private bool _stopping;

    public DockHost(AppSettings settings, SettingsStore store, Func<IntPtr> watchdogWindow)
    {
        _settings = settings;
        _store = store;
        _watchdogWindow = watchdogWindow;
        _trayTimer.Tick += (_, _) => CheckOwnTray();
    }

    public bool IsRunning => _windows.Count > 0;

    /// <summary>
    /// Raised after the dock stopped (native taskbar already restored) because one of its windows
    /// was closed or destroyed from outside. The app treats it as a request to exit.
    /// </summary>
    public event Action<string>? Lost;

    public void Apply()
    {
        if (_settings.Dock.Enabled) Start();
        else Stop();
        SyncWinKeyHook();
        WeatherNow.SetEnabled(_settings.Dock.Enabled && _settings.Dock.Weather);
        foreach (var w in _windows) w.ApplyExtras();
    }

    // The hook only exists while the dock runs: without a dock, the Windows key must open Start.
    private void SyncWinKeyHook()
    {
        var want = _windows.Count > 0 && _settings.Dock.WinKeyShowsDock;
        if (want && _winKey is null)
        {
            _winKey = new WinKeyHook();
            _winKey.Tapped += OnWinKeyTapped;
            _winKey.Escape += () => _windows.ForEach(w => w.ReleaseKeyHold());
        }
        else if (!want && _winKey is not null)
        {
            _winKey.Dispose();
            _winKey = null;
        }
    }

    // The dock on the monitor under the cursor, like Start opening where the user is working.
    private void OnWinKeyTapped()
    {
        Native.GetCursorPos(out var p);
        var monitor = TaskbarNative.MonitorFromPoint(p, TaskbarNative.MONITOR_DEFAULTTOPRIMARY);
        var target = _windows.FirstOrDefault(w => w.MonitorHandle == monitor) ?? _windows.FirstOrDefault();
        foreach (var w in _windows)
        {
            if (w == target) w.ToggleFromKey();
            else w.ReleaseKeyHold();
        }
    }

    private void Start()
    {
        if (_windows.Count > 0) return;
        try
        {
            var dryRun = DebugFlags.IsSet("dock-dryrun");
            if (_settings.Dock.Pins is null)
            {
                _settings.Dock.Pins = PinCatalog.SeedFromWindows();
                _store.Save(_settings);
            }
            else
            {
                _settings.Dock.Pins = PinCatalog.WithoutMissing(_settings.Dock.Pins);
            }

            if (!_watchdogStarted)
            {
                Watchdog.Start(_watchdogWindow());
                _watchdogStarted = true;
            }
            _hider = new TaskbarHider(dryRun);
            _hider.Hide();
            _services = new ShellServices();
            _catalog = new PinCatalog();
            CreateWindows();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            _explorerTray = TaskbarRecovery.FindExplorerTray();
            WatchOwnTray();
            Log.Info($"dock: started dryRun={dryRun} pins={_settings.Dock.Pins.Count}");
        }
        catch (Exception ex)
        {
            Log.Error("dock: start failed, restoring the native taskbar", ex);
            Stop();
        }
    }

    public void Stop()
    {
        if (_stopping || (_windows.Count == 0 && _services is null && _hider is null)) return;
        _stopping = true;
        try
        {
            _trayTimer.Stop();
            _ownTray = IntPtr.Zero;
            _winKey?.Dispose();
            _winKey = null;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            CloseWindows();
            try
            {
                _services?.Dispose();
            }
            catch (Exception ex)
            {
                Log.Error("dock: dispose shell services", ex);
            }
            _services = null;
            _catalog?.Dispose();
            _catalog = null;
            _hider?.Restore();
            _hider = null;
            Log.Info("dock: stopped");
        }
        finally
        {
            _stopping = false;
        }
    }

    // One dock per monitor, like Windows' primary and secondary taskbars.
    private void CreateWindows()
    {
        var mode = TaskbarApps.FromRegistry(Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "MMTaskbarMode", null));
        foreach (var (monitor, isPrimary) in Monitors.Handles())
        {
            var window = new DockWindow(_services!, _catalog!, _settings, _store, monitor, isPrimary, mode);
            window.TaskbarCreated += OnTaskbarCreated;
            window.Closed += OnWindowClosed;
            if (isPrimary)
            {
                window.RestartRequested += () => _dispatcher.BeginInvoke(() =>
                {
                    Stop();
                    Apply();
                });
            }
            window.Initialize();
            _windows.Add(window);
        }
        Log.Info($"dock: {_windows.Count} window(s), apps mode {mode}");
    }

    private void CloseWindows()
    {
        foreach (var window in _windows)
        {
            window.Closed -= OnWindowClosed;
            try
            {
                window.Close();
            }
            catch (Exception ex)
            {
                Log.Error("dock: close window", ex);
            }
        }
        _windows.Clear();
    }

    // Monitors plugged in, unplugged or rearranged: monitor handles change, so rebuild the docks.
    // SystemEvents raises this on its own thread: marshal to the UI thread that owns the windows.
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _dispatcher.BeginInvoke(() =>
        {
            if (_stopping || _windows.Count == 0 || _services is null) return;
            Log.Info("dock: display settings changed, rebuilding windows");
            CloseWindows();
            CreateWindows();
        });

    // A WM_CLOSE from outside (taskkill without /F) can destroy ManagedShell's tray window alone; the
    // dock would keep running without a tray while the native taskbar stays hidden. Polled, because
    // the window belongs to ManagedShell and has no event we can hook.
    private void WatchOwnTray()
    {
        _ownTray = TaskbarRecovery.FindOwnTray();
        _trayWatch = new TrayWindowWatch();
        if (_ownTray == IntPtr.Zero)
        {
            Log.Info("dock: own tray window not found; not watched");
            return;
        }
        _trayTimer.Start();
    }

    private void CheckOwnTray()
    {
        if (_ownTray == IntPtr.Zero) return;
        var alive = TaskbarNative.IsWindow(_ownTray);
        var replacement = alive ? IntPtr.Zero : TaskbarRecovery.FindOwnTray();
        switch (_trayWatch.Check(alive, replacement != IntPtr.Zero))
        {
            case TrayCheck.Adopt:
                Log.Info($"dock: tray window replaced 0x{_ownTray.ToInt64():X} -> 0x{replacement.ToInt64():X}");
                _ownTray = replacement;
                break;
            case TrayCheck.Lost:
                OnLost($"tray window lost 0x{_ownTray.ToInt64():X}");
                break;
        }
    }

    // Closed from outside (WM_CLOSE from taskkill or another tool): without the dock window the
    // user would have no taskbar at all, so stop and give the native one back.
    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_stopping) return;
        OnLost("window closed externally");
    }

    private void OnLost(string reason)
    {
        Log.Info($"dock: {reason} (hiding={_hider?.IsHiding == true}), restoring the native taskbar");
        Stop();
        Lost?.Invoke(reason);
    }

    private void OnTaskbarCreated()
    {
        _hider?.Enforce();
        var tray = TaskbarRecovery.FindExplorerTray();
        if (tray == IntPtr.Zero || tray == _explorerTray) return;
        _explorerTray = tray;
        Log.Info("dock: explorer restarted, reloading windows");
        _services?.ReloadTasks();
    }

    public void Dispose() => Stop();
}
