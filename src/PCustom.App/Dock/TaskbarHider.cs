using System.IO;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Dock;

namespace PCustom.App.Dock;

/// <summary>
/// Hides explorer's primary taskbar and keeps it hidden: sets the shell-wide auto-hide state (so the
/// work area spans the whole monitor and maximized windows use the full height) and hides the
/// primary Shell_TrayWnd and every secondary Shell_SecondaryTrayWnd (each monitor has its own dock).
/// Invariant: the taskbar is never hidden unless a guard file is on disk first.
/// </summary>
internal sealed class TaskbarHider
{
    private readonly bool _dryRun;
    private readonly DispatcherTimer _monitor = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _wantHidden;
    private IntPtr _tray;
    private int _originalState = TaskbarGuardFile.UnknownState;

    public TaskbarHider(bool dryRun)
    {
        _dryRun = dryRun;
        _monitor.Tick += (_, _) => Enforce();
    }

    public bool IsHiding => _wantHidden;

    public void Hide()
    {
        if (_wantHidden) return;
        _wantHidden = true;
        _tray = IntPtr.Zero;
        Enforce();
        if (_wantHidden) _monitor.Start();
    }

    /// <summary>
    /// Idempotent: (re)applies auto-hide when explorer's taskbar window is new (first run, or explorer
    /// restarted) and hides the window whenever explorer shows it again. Runs every 200 ms and on
    /// TaskbarCreated.
    /// </summary>
    public void Enforce()
    {
        if (!_wantHidden) return;
        var tray = TaskbarRecovery.FindExplorerTray();
        if (tray == IntPtr.Zero) return; // explorer not up yet (sign-in) or restarting

        if (tray != _tray)
        {
            if (_originalState == TaskbarGuardFile.UnknownState)
            {
                var state = TaskbarRecovery.GetState(tray);
                if (!_dryRun && !TryWriteGuard(state)) return;
                _originalState = state;
            }
            _tray = tray;
            if (_dryRun)
            {
                Log.Info($"taskbar dry-run: would hide tray 0x{tray.ToInt64():X} (state {_originalState})");
                return;
            }
            TaskbarRecovery.SetState(tray, _originalState | TaskbarNative.ABS_AUTOHIDE);
            Log.Info($"taskbar hidden: tray 0x{tray.ToInt64():X} original state {_originalState}");
        }

        if (_dryRun) return;
        if (Native.IsWindowVisible(tray)) TaskbarNative.ShowWindowAsync(tray, TaskbarNative.SW_HIDE);
        // The other monitors have their own docks. Restored with the primary (RestoreFromGuards).
        foreach (var secondary in TaskbarRecovery.FindExplorerSecondaryTrays())
        {
            if (Native.IsWindowVisible(secondary)) TaskbarNative.ShowWindowAsync(secondary, TaskbarNative.SW_HIDE);
        }
    }

    private bool TryWriteGuard(int state)
    {
        try
        {
            TaskbarGuardFile.Write(TaskbarRecovery.OwnGuardPath,
                new TaskbarGuard(state, Environment.ProcessId, DateTime.UtcNow));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No guard, no hiding: a crash would leave nothing to restore from.
            Log.Error("taskbar guard write; staying visible", ex);
            _wantHidden = false;
            _monitor.Stop();
            return false;
        }
    }

    /// <summary>
    /// Shows the native taskbar again with its original state and deletes the guard. Call only after
    /// ManagedShell is disposed, so the AppBar message reaches explorer directly.
    /// </summary>
    public void Restore()
    {
        _monitor.Stop();
        if (!_wantHidden) return;
        _wantHidden = false;
        _tray = IntPtr.Zero;
        if (_dryRun)
        {
            Log.Info("taskbar dry-run: would restore");
            return;
        }
        TaskbarRecovery.RestoreFromGuards(broadcastTaskbarCreated: false, force: true);
        _originalState = TaskbarGuardFile.UnknownState;
    }
}
