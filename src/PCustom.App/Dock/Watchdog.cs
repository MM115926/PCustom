using System.ComponentModel;
using System.Diagnostics;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;

namespace PCustom.App.Dock;

/// <summary>
/// A second PCustom.App process (<c>--watchdog &lt;pid&gt; &lt;hwnd&gt;</c>) that restores the native taskbar
/// when the main process dies in a way no in-process handler sees (kill, FailFast, stack overflow)
/// or when its UI thread hangs while the taskbar is hidden.
/// </summary>
internal static class Watchdog
{
    public const string Arg = "--watchdog";
    private const int PollMs = 2000;
    private const uint PingTimeoutMs = 2000;
    private const int HungPingsBeforeKill = 5;

    /// <summary>Starts the watchdog for this process; <paramref name="uiWindow"/> is pinged for hangs.</summary>
    public static void Start(IntPtr uiWindow)
    {
        try
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
            using var p = Process.Start(new ProcessStartInfo(exe,
                $"{Arg} {Environment.ProcessId} {uiWindow.ToInt64()}") { UseShellExecute = false });
            Log.Info($"watchdog started pid={p?.Id}");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // The in-process handlers and the next start still restore; the dock keeps working.
            Log.Error("watchdog start", ex);
        }
    }

    public static void Run(string[] args)
    {
        if (args.Length < 3 || !int.TryParse(args[1], out var pid) || !long.TryParse(args[2], out var hwndValue))
        {
            Log.Info("watchdog: bad arguments");
            return;
        }
        var hwnd = (IntPtr)hwndValue;
        Process parent;
        try
        {
            parent = Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            TaskbarRecovery.RestoreFromGuards(broadcastTaskbarCreated: true, force: false);
            return;
        }

        Log.Info($"watchdog: watching pid={pid}");
        using (parent)
        {
            var hung = 0;
            while (!parent.WaitForExit(PollMs))
            {
                hung = Responds(hwnd) ? 0 : hung + 1;
                if (hung < HungPingsBeforeKill) continue;
                hung = 0;
                // A hang only becomes an emergency while the native taskbar is hidden.
                if (!TaskbarRecovery.AnyGuard()) continue;
                Log.Info("watchdog: UI thread hung with the taskbar hidden; terminating PCustom");
                try
                {
                    parent.Kill();
                    parent.WaitForExit(5000);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    Log.Error("watchdog: kill", ex);
                }
                break;
            }
        }

        // Normal exit already deleted the guards, so these are no-ops then.
        TaskbarRecovery.RestoreFromGuards(broadcastTaskbarCreated: true, force: false);
        PCustom.App.Osd.NativeVolumeFlyout.RestoreFromGuard();
        Log.Info("watchdog: done");
    }

    private static bool Responds(IntPtr hwnd)
    {
        // A destroyed window during shutdown is not a hang.
        if (!TaskbarNative.IsWindow(hwnd)) return true;
        return TaskbarNative.SendMessageTimeout(hwnd, TaskbarNative.WM_NULL, IntPtr.Zero, IntPtr.Zero,
            TaskbarNative.SMTO_ABORTIFHUNG, PingTimeoutMs, out _) != IntPtr.Zero;
    }
}
