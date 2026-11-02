using PCustom.App.Diagnostics;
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
    private TaskbarHider? _hider;
    private ShellServices? _services;
    private PinCatalog? _catalog;
    private DockWindow? _window;
    private IntPtr _explorerTray;
    private bool _watchdogStarted;
    private bool _stopping;

    public DockHost(AppSettings settings, SettingsStore store, Func<IntPtr> watchdogWindow)
    {
        _settings = settings;
        _store = store;
        _watchdogWindow = watchdogWindow;
    }

    public bool IsRunning => _window is not null;

    public void Apply()
    {
        if (_settings.Dock.Enabled) Start();
        else Stop();
    }

    private void Start()
    {
        if (_window is not null) return;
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
            _window = new DockWindow(_services, _catalog, _settings, _store);
            _window.TaskbarCreated += OnTaskbarCreated;
            _window.Closed += OnWindowClosed;
            _window.Initialize();
            _explorerTray = TaskbarRecovery.FindExplorerTray();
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
        if (_stopping || (_window is null && _services is null && _hider is null)) return;
        _stopping = true;
        try
        {
            try
            {
                _window?.Close();
            }
            catch (Exception ex)
            {
                Log.Error("dock: close window", ex);
            }
            _window = null;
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

    // Closed from outside (WM_CLOSE from taskkill or another tool): without the dock window the
    // user would have no taskbar at all, so stop and give the native one back.
    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_stopping) return;
        Log.Info("dock: window closed externally, restoring the native taskbar");
        Stop();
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
