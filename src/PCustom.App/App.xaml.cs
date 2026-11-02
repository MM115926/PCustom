using System.Windows;
using PCustom.App.Diagnostics;
using PCustom.App.Dock;
using PCustom.App.Modules;
using PCustom.App.Modules.WhatsApp;
using PCustom.App.Shell;
using PCustom.Core.Settings;

namespace PCustom.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private ModuleHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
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

        var store = new SettingsStore(SettingsStore.DefaultPath);
        var settings = store.Load();
        _host = new ModuleHost(CreateModules());
        var window = new EdgeWindow(_host, store, settings);
        MainWindow = window;
        window.Show();
        _ = StartupRegistration.ApplyAsync(settings.LaunchAtStartup);
        ShellSpike.RunIfRequested();
    }

    private static IWidgetModule[] CreateModules() => new IWidgetModule[]
    {
        new WhatsAppModule(new WindowsNotificationSource()),
    };

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.StopAll();
        Log.Info("exit");
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
