using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Dock;

namespace PCustom.App.Dock;

/// <summary>"Finalizar tarea": ends the programs that own some windows, without asking them, as Windows does.</summary>
internal static class TaskEnder
{
    private const string FrameHost = "ApplicationFrameHost";

    private delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr l);

    /// <summary>The programs that can be ended among those owning the windows.</summary>
    public static IReadOnlyList<int> Owners(IEnumerable<nint> windows)
    {
        var result = new List<int>();
        foreach (var pid in windows.Select(Owner).Distinct())
        {
            if (pid != 0 && EndTaskPolicy.CanEnd(NameOf(pid))) result.Add(pid);
        }
        return result;
    }

    /// <summary>Ends them; false when one refused (a program running as administrator).</summary>
    public static bool End(IEnumerable<int> owners)
    {
        var ok = true;
        foreach (var pid in owners)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                var name = process.ProcessName;
                process.Kill();
                Log.Info($"dock: ended task {name}");
            }
            catch (ArgumentException)
            {
                // Already gone.
            }
            catch (InvalidOperationException)
            {
                // Exited meanwhile.
            }
            catch (Win32Exception ex)
            {
                Log.Info($"dock: could not end a task ({ex.NativeErrorCode})");
                ok = false;
            }
        }
        return ok;
    }

    // A packaged app's window belongs to the frame host: the app is the process behind its content.
    private static int Owner(nint window)
    {
        Native.GetWindowThreadProcessId(window, out var pid);
        if (pid == 0 || NameOf((int)pid) != FrameHost) return (int)pid;
        var inner = 0;
        EnumChildWindows(window, (child, _) =>
        {
            Native.GetWindowThreadProcessId(child, out var childPid);
            if (childPid == pid) return true;
            inner = (int)childPid;
            return false;
        }, IntPtr.Zero);
        return inner;
    }

    private static string? NameOf(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
