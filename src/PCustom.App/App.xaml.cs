using System.Windows;
using System.Windows.Interop;
using PCustom.App.Diagnostics;
using PCustom.App.Clock;
using PCustom.App.Dock;
using PCustom.App.Launcher;
using PCustom.App.Modules;
using PCustom.App.Modules.Chat;
using PCustom.App.Modules.Claude;
using PCustom.App.Modules.PcStats;
using PCustom.App.Shell;
using PCustom.Core.Settings;

namespace PCustom.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private ModuleHost? _host;
    private DockHost? _dock;
    private LauncherHost? _launcher;
    private ClockHost? _clock;
    private PCustom.App.Info.InfoHost? _info;
    private PCustom.App.Desk.DeskHost? _desk;
    private PCustom.App.Updates.Updater? _updater;
    private PCustom.App.Alarms.TodoService? _todos;
    private PCustom.App.Search.SearchHost? _search;
    private PCustom.App.Alarms.AlarmService? _alarms;
    private PCustom.App.Osd.OsdHost? _osd;
    private bool _exitRequested;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Helper modes run before the single-instance check: they must work while PCustom runs.
        if (e.Args.Length > 0 && e.Args[0] == "--restore-taskbar")
        {
            Log.Info("rescue: --restore-taskbar");
            TaskbarRecovery.RunRescue();
            Shutdown();
            return;
        }
        if (e.Args.Length > 0 && e.Args[0] == Watchdog.Arg)
        {
            Watchdog.Run(e.Args);
            Shutdown();
            return;
        }

        _singleInstance = new Mutex(true, "PCustom.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Log.Info("startup");
        // An always-on widget must survive a bad frame in one module; the error is logged, not hidden.
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("unhandled", args.Exception);
            args.Handled = true;
        };

        // The process is going down: show the native taskbar now without blocking; the watchdog or
        // the next start completes the restore from the guard file.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Error("fatal", args.ExceptionObject as Exception ?? new InvalidOperationException("non-exception throw"));
            TaskbarRecovery.EmergencyShow();
            PCustom.App.Osd.NativeVolumeFlyout.Restore();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            if (_dock?.IsRunning == true) TaskbarRecovery.EmergencyShow();
            PCustom.App.Osd.NativeVolumeFlyout.Restore();
        };
        SessionEnding += (_, _) =>
        {
            Log.Info("session ending");
            _exitRequested = true;
            _launcher?.Flush();
            PCustom.App.Osd.NativeVolumeFlyout.Restore();
            _dock?.Stop();
        };

        // A previous run that died with the native taskbar hidden left a guard behind.
        if (TaskbarRecovery.RestoreFromGuards(broadcastTaskbarCreated: true, force: false))
            Log.Info("startup: restored the native taskbar left hidden by a previous run");

        var store = new SettingsStore(SettingsStore.DefaultPath);
        var settings = store.Load();
        Collapsible.Init(settings, store);
        _host = new ModuleHost(CreateModules());
        var window = new EdgeWindow(_host, store, settings);
        MainWindow = window;
        // Destroyed from outside (taskkill without /F closes its hidden owner): with
        // OnExplicitShutdown the process would otherwise live on with no window at all.
        window.Closed += (_, _) => RequestExit("widget window closed externally");
        window.Show();
        _ = StartupRegistration.ApplyAsync(settings.LaunchAtStartup);

        _dock = new DockHost(settings, store, () => new WindowInteropHelper(window).Handle);
        window.SettingsChanged += _dock.Apply;
        _dock.Lost += reason => RequestExit($"dock {reason}");
        _dock.Apply();

        _launcher = new LauncherHost(settings, store);
        window.SettingsChanged += _launcher.Apply;
        _launcher.Apply();

        _clock = new ClockHost(settings, store);
        window.SettingsChanged += _clock.Apply;
        _clock.Apply();

        _info = new PCustom.App.Info.InfoHost(settings, store);
        window.SettingsChanged += _info.Apply;
        _info.Apply();

        _desk = new PCustom.App.Desk.DeskHost(settings, store);
        window.SettingsChanged += _desk.Apply;
        _desk.Apply();

        _updater = new PCustom.App.Updates.Updater(settings, store);
        _updater.Start();

        _search = new PCustom.App.Search.SearchHost(settings);
        window.SettingsChanged += _search.Apply;
        _search.Apply();

        if (!Edition.Lite) ClaudeUsageReader.StartBackground();

        _alarms = new PCustom.App.Alarms.AlarmService(settings, store);
        _alarms.Start();

        _todos = new PCustom.App.Alarms.TodoService(settings, store);
        _todos.Start();

        _osd = new PCustom.App.Osd.OsdHost(Dispatcher, settings);
        window.SettingsChanged += _osd.Apply;
        _osd.Start();
    }

    /// <summary>
    /// The one orderly way out: the dock stops (native taskbar restored, guard deleted) while the UI
    /// thread and every window are still alive, then the app shuts down. Later calls are no-ops, so
    /// windows closed by the shutdown itself do not log a second request.
    /// </summary>
    internal void RequestExit(string reason)
    {
        if (_exitRequested) return;
        _exitRequested = true;
        Log.Info($"exit requested: {reason}");
        _dock?.Stop();
        Shutdown();
    }

    private static IWidgetModule[] CreateModules()
    {
        var toasts = new WindowsNotificationSource();
        return Edition.Lite
            ? new IWidgetModule[] { ChatModule.WhatsApp(toasts), ChatModule.Instagram(toasts), new PcStatsModule() }
            : new IWidgetModule[]
            {
                ChatModule.WhatsApp(toasts), ChatModule.Instagram(toasts), new ClaudeModule(), new PcStatsModule(),
            };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exitRequested = true;
        _dock?.Stop();
        _launcher?.Stop();
        _clock?.Stop();
        _info?.Stop();
        _desk?.Stop();
        _search?.Stop();
        _alarms?.Stop();
        _todos?.Stop();
        _osd?.Stop();
        _host?.StopAll();
        _updater?.Stop();
        _updater?.InstallOnExit();
        Log.Info("exit");
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
