using System.IO;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTasks;
using PCustom.App.Diagnostics;

namespace PCustom.App.Dock;

/// <summary>
/// Temporary probe (deleted in Task 14): proves ManagedShell lists windows and tray icons inside
/// PCustom without touching the native taskbar. Runs once when the "dock-spike" flag exists.
/// </summary>
internal static class ShellSpike
{
    public static void RunIfRequested()
    {
        if (!DebugFlags.Consume("dock-spike")) return;
        Log.Info("spike: starting ManagedShell");
        EnvironmentHelper.IsAppRunningAsShell = false;
        ShellLogger.Severity = LogSeverity.Error;
        var config = ShellManager.DefaultShellConfig;
        config.AutoStartTasksService = false;
        config.AutoStartTrayService = false;
        var manager = new ShellManager(config);
        manager.Tasks.Initialize(true);
        manager.NotificationArea.Initialize();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            // Executable names only: window and tray titles can carry message contents.
            var windows = manager.Tasks.GroupedWindows.Cast<ApplicationWindow>().ToList();
            var exes = windows.Select(w => Path.GetFileName(w.WinFileName ?? "?"))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            Log.Info($"spike: windows={windows.Count} withAumid={windows.Count(w => !string.IsNullOrEmpty(w.AppUserModelID))} " +
                $"exes={string.Join(",", exes)}");
            Log.Info($"spike: tray={manager.NotificationArea.TrayIcons.Count} " +
                $"pinned={manager.NotificationArea.PinnedIcons.Cast<object>().Count()} failed={manager.NotificationArea.IsFailed}");
            manager.Dispose();
            Log.Info("spike: disposed");
        };
        timer.Start();
    }
}
