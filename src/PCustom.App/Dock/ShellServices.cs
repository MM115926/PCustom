using System.Collections.Specialized;
using ManagedShell;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using Microsoft.Win32;
using PCustom.App.Diagnostics;
using PCustom.Core.Dock;

namespace PCustom.App.Dock;

/// <summary>
/// Owns the ManagedShell instance: the window list (TasksService) and the tray (our own
/// Shell_TrayWnd that apps register their notify icons with). Not started unless the dock is on.
/// </summary>
internal sealed class ShellServices : IDisposable
{
    private readonly HashSet<string> _promotedTrayPaths;

    public ShellServices()
    {
        // Explorer stays the shell; ManagedShell must not take the "running as shell" code paths.
        EnvironmentHelper.IsAppRunningAsShell = false;
        ShellLogger.Severity = LogSeverity.Error;
        ShellLogger.Log += OnShellLog;

        var config = ShellManager.DefaultShellConfig;
        config.AutoStartTasksService = false;
        config.AutoStartTrayService = false;
        config.TaskIconSize = IconSize.Large;
        Manager = new ShellManager(config);

        _promotedTrayPaths = ReadPromotedTrayPaths();
        ForgetStaleCloakHook();
        Manager.Tasks.Initialize(true);
        ((INotifyCollectionChanged)Manager.NotificationArea.TrayIcons).CollectionChanged += OnTrayIconsChanged;
        Manager.NotificationArea.Initialize();
        if (Manager.NotificationArea.IsFailed) Log.Info("dock: tray service failed to start");
        Log.Info($"dock: shell services started, promoted tray paths={_promotedTrayPaths.Count}");
    }

    public ShellManager Manager { get; }

    public NotificationArea Tray => Manager.NotificationArea;

    /// <summary>The live, taskbar-eligible windows (ManagedShell's filtered view).</summary>
    public IEnumerable<ApplicationWindow> Windows => Manager.Tasks.GroupedWindows.Cast<ApplicationWindow>();

    public INotifyCollectionChanged WindowsChanged => (INotifyCollectionChanged)Manager.Tasks.GroupedWindows;

    /// <summary>Explorer restarted: drop and re-enumerate windows (stale File Explorer windows otherwise linger).</summary>
    public void ReloadTasks()
    {
        Manager.Tasks.Dispose();
        ForgetStaleCloakHook();
        Manager.Tasks.Initialize(true);
    }

    // TasksService keeps its cloak WinEvent hook in a static field that Dispose unhooks but does not
    // clear (ManagedShell 0.0.374), so a second Initialize in this process would skip re-hooking and
    // windows cloaked/uncloaked later (virtual desktops, UWP frames) would never update. Only called
    // when no TasksService of ours is initialized, so the stored handle is already unhooked.
    private static void ForgetStaleCloakHook()
    {
        var field = typeof(TasksService).GetField("cloakEventHook",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        if (field?.GetValue(null) is not IntPtr hook)
        {
            Log.Info("dock: cloak hook field not found; cloak tracking may stop after a reload");
            return;
        }
        if (hook != IntPtr.Zero) field.SetValue(null, IntPtr.Zero);
    }

    public void Dispose()
    {
        ((INotifyCollectionChanged)Manager.NotificationArea.TrayIcons).CollectionChanged -= OnTrayIconsChanged;
        // Destroys our tray window and broadcasts TaskbarCreated, so apps re-add icons to explorer.
        Manager.Dispose();
        ShellLogger.Log -= OnShellLog;
        Log.Info("dock: shell services stopped");
    }

    // Mirrors the user's Windows 11 choice of which tray icons show on the taskbar.
    private void OnTrayIconsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is null) return;
        foreach (NotifyIcon icon in e.NewItems)
        {
            if (!icon.IsPinned && !string.IsNullOrEmpty(icon.Path) && _promotedTrayPaths.Contains(icon.Path)) icon.Pin();
        }
    }

    private static HashSet<string> ReadPromotedTrayPaths()
    {
        var entries = new List<(string?, int?)>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            if (root is not null)
            {
                foreach (var name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name);
                    entries.Add((k?.GetValue("ExecutablePath") as string, k?.GetValue("IsPromoted") as int?));
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            Log.Error("dock: tray promotion read", ex);
        }
        var folders = new Dictionary<Guid, string>
        {
            [new Guid("6D809377-6AF0-444B-8957-A3773F02200E")] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            [new Guid("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E")] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            [new Guid("1AC14E77-02E7-4E5D-B744-2EB1AE5198B7")] = Environment.GetFolderPath(Environment.SpecialFolder.System),
            [new Guid("F38BF404-1D43-42F2-9305-67DE0B28FC23")] = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        };
        return TrayPromotion.PromotedPaths(entries, folders);
    }

    // Errors only: ManagedShell's debug/info lines include window and tray titles, which can carry
    // message contents and must not reach the log.
    private static void OnShellLog(object sender, LogEventArgs e)
    {
        if (e.Severity < LogSeverity.Error) return;
        Log.Info($"managedshell {e.Severity}: {e.Message}" + (e.Exception is { } ex ? $" ({ex.GetType().Name}: {ex.Message})" : ""));
    }
}
