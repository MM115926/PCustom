using System.Runtime.InteropServices;

namespace PCustom.App.Interop;

/// <summary>
/// Starts a packaged app through the shell. A process started directly from inside the PCustom
/// package inherits its package context, and Windows Terminal's wt.exe alias does nothing there.
/// </summary>
internal static class AppActivation
{
    public const string WindowsTerminal = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";

    /// <returns>The started process id; throws <see cref="COMException"/> when the app cannot start.</returns>
    public static uint Activate(string appUserModelId, string arguments)
    {
        var manager = (IApplicationActivationManager)new ApplicationActivationManager();
        Marshal.ThrowExceptionForHR(manager.ActivateApplication(appUserModelId, arguments, 0, out var pid));
        return pid;
    }

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        [PreserveSig]
        int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
            [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out uint processId);
    }

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager;
}
