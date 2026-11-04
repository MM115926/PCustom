using System.Diagnostics;
using System.IO;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;

namespace PCustom.App.Dock;

internal enum PowerAction { Lock, SignOut, Sleep, Restart, Shutdown }

/// <summary>The dock's power menu. Shutdown, restart and sign-out end the session, which raises
/// SessionEnding: the dock stops and the native taskbar is restored before Windows goes down.</summary>
internal static class PowerActions
{
    public static readonly (string Label, PowerAction Action)[] All =
    {
        ("Bloquear", PowerAction.Lock),
        ("Cerrar sesión", PowerAction.SignOut),
        ("Suspender", PowerAction.Sleep),
        ("Reiniciar", PowerAction.Restart),
        ("Apagar", PowerAction.Shutdown),
    };

    public static void Run(PowerAction action)
    {
        try
        {
            switch (action)
            {
                case PowerAction.Lock:
                    TaskbarNative.LockWorkStation();
                    break;
                case PowerAction.Sleep:
                    TaskbarNative.SetSuspendState(false, false, false);
                    break;
                case PowerAction.SignOut:
                    Shutdown("/l");
                    break;
                case PowerAction.Restart:
                    Shutdown("/r /t 0");
                    break;
                case PowerAction.Shutdown:
                    // /hybrid keeps Fast Startup, like Shut down in Start.
                    Shutdown("/s /hybrid /t 0");
                    break;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error($"dock: power {action}", ex);
        }
    }

    private static void Shutdown(string args) =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        })?.Dispose();
}
