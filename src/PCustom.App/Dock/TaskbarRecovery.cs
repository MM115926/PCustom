using System.IO;
using System.Runtime.InteropServices;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Dock;

namespace PCustom.App.Dock;

/// <summary>
/// Thread-agnostic native-taskbar primitives and the guard-driven restore used by every safety
/// path: normal exit, the next start, the watchdog and the <c>--restore-taskbar</c> rescue.
/// </summary>
internal static class TaskbarRecovery
{
    private static readonly string LocalAppData =
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Where this process writes its guard (MSIX redirects it when packaged).</summary>
    public static string OwnGuardPath => TaskbarGuardFile.CandidatePaths(LocalAppData)[0];

    /// <summary>
    /// Explorer's primary taskbar. ManagedShell's tray service registers its own Shell_TrayWnd in
    /// our process, so the match is by owner: the process that owns the shell (desktop) window.
    /// </summary>
    public static IntPtr FindExplorerTray()
    {
        var shell = TaskbarNative.GetShellWindow();
        if (shell == IntPtr.Zero) return IntPtr.Zero;
        Native.GetWindowThreadProcessId(shell, out var shellPid);
        var h = IntPtr.Zero;
        while ((h = TaskbarNative.FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero)
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == shellPid) return h;
        }
        return IntPtr.Zero;
    }

    /// <summary>Explorer's taskbars on the other monitors (Shell_SecondaryTrayWnd).</summary>
    public static List<IntPtr> FindExplorerSecondaryTrays()
    {
        var result = new List<IntPtr>();
        var shell = TaskbarNative.GetShellWindow();
        if (shell == IntPtr.Zero) return result;
        Native.GetWindowThreadProcessId(shell, out var shellPid);
        var h = IntPtr.Zero;
        while ((h = TaskbarNative.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == shellPid) result.Add(h);
        }
        return result;
    }

    private static void ShowSecondaryTrays()
    {
        foreach (var h in FindExplorerSecondaryTrays()) TaskbarNative.ShowWindowAsync(h, TaskbarNative.SW_SHOWNA);
    }

    /// <summary>The Shell_TrayWnd that ManagedShell's tray service created in this process, if any.</summary>
    public static IntPtr FindOwnTray()
    {
        var h = IntPtr.Zero;
        while ((h = TaskbarNative.FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero)
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == (uint)Environment.ProcessId) return h;
        }
        return IntPtr.Zero;
    }

    public static int GetState(IntPtr tray)
    {
        var abd = new TaskbarNative.APPBARDATA { cbSize = Marshal.SizeOf<TaskbarNative.APPBARDATA>(), hWnd = tray };
        return (int)TaskbarNative.SHAppBarMessage(TaskbarNative.ABM_GETSTATE, ref abd);
    }

    public static void SetState(IntPtr tray, int state)
    {
        var abd = new TaskbarNative.APPBARDATA
        {
            cbSize = Marshal.SizeOf<TaskbarNative.APPBARDATA>(),
            hWnd = tray,
            lParam = (IntPtr)state,
        };
        TaskbarNative.SHAppBarMessage(TaskbarNative.ABM_SETSTATE, ref abd);
    }

    /// <summary>
    /// Shows explorer's taskbar without blocking (posted, not sent). Safe from any thread, including
    /// an unhandled-exception handler. Leaves the auto-hide state and the guard for a full restore.
    /// </summary>
    public static void EmergencyShow()
    {
        try
        {
            var tray = FindExplorerTray();
            if (tray != IntPtr.Zero) TaskbarNative.ShowWindowAsync(tray, TaskbarNative.SW_SHOWNA);
            ShowSecondaryTrays();
        }
        catch (Exception)
        {
            // Last-chance path while the process is dying: nothing left to report to.
        }
    }

    /// <summary>
    /// Restores the native taskbar if any guard is on disk (or always, with
    /// <paramref name="force"/>): auto-hide state back to the recorded value, window shown,
    /// guards deleted. <paramref name="broadcastTaskbarCreated"/> makes apps re-add their tray icons
    /// to explorer after our tray service died without handing them back. Guards are kept when
    /// explorer's taskbar does not exist yet, so a later attempt still restores.
    /// Must not run while this process's own tray service is alive (ABM messages would go to it).
    /// </summary>
    public static bool RestoreFromGuards(bool broadcastTaskbarCreated, bool force)
    {
        var found = new List<(string Path, TaskbarGuard Guard)>();
        foreach (var path in TaskbarGuardFile.CandidatePaths(LocalAppData))
        {
            if (TaskbarGuardFile.Read(path) is { } g) found.Add((path, g));
        }
        if (found.Count == 0 && !force) return false;

        var newest = found.OrderByDescending(f => f.Guard.HiddenAtUtc).Select(f => f.Guard).FirstOrDefault();
        var state = TaskbarGuardFile.StateToRestore(newest);
        var tray = FindExplorerTray();
        if (tray == IntPtr.Zero)
        {
            Log.Info($"taskbar restore: explorer taskbar not found, {found.Count} guard(s) kept");
            return found.Count > 0;
        }

        SetState(tray, state);
        TaskbarNative.ShowWindowAsync(tray, TaskbarNative.SW_SHOWNA);
        ShowSecondaryTrays();
        if (broadcastTaskbarCreated)
        {
            TaskbarNative.SendNotifyMessage(TaskbarNative.HWND_BROADCAST,
                TaskbarNative.RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
        }
        foreach (var (path, _) in found) TaskbarGuardFile.Delete(path);
        Log.Info($"taskbar restore: state={state} guards={found.Count} force={force} broadcast={broadcastTaskbarCreated}");
        return true;
    }

    /// <summary>
    /// <c>PCustom.App.exe --restore-taskbar</c>: stops every other PCustom process (a running dock
    /// would hide the taskbar again; a hung one would block the AppBar messages), then restores.
    /// </summary>
    public static void RunRescue()
    {
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("PCustom.App"))
        {
            using (p)
            {
                if (p.Id == Environment.ProcessId) continue;
                try
                {
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    Log.Error("rescue: kill", ex);
                }
            }
        }
        RestoreFromGuards(broadcastTaskbarCreated: true, force: true);
    }

    /// <summary>True when any guard is on disk, i.e. PCustom may be hiding the taskbar.</summary>
    public static bool AnyGuard() =>
        TaskbarGuardFile.CandidatePaths(LocalAppData).Any(File.Exists);
}
