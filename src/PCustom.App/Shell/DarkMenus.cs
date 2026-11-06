using System.Runtime.InteropServices;
using PCustom.App.Diagnostics;

namespace PCustom.App.Shell;

/// <summary>
/// Windows' own popup menus shown by PCustom (a file's right-click menu in a box) drawn dark, like
/// the rest of the app. Uses uxtheme's unnamed exports (ordinal 135 and 136) that Explorer and
/// other apps use; on a Windows without them nothing changes.
/// </summary>
internal static class DarkMenus
{
    private const int ForceDark = 2;

    public static void Apply()
    {
        try
        {
            SetPreferredAppMode(ForceDark);
            FlushMenuThemes();
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            Log.Info("menus: dark mode not available");
        }
    }

    [DllImport("uxtheme.dll", EntryPoint = "#135")]
    private static extern int SetPreferredAppMode(int mode);

    [DllImport("uxtheme.dll", EntryPoint = "#136")]
    private static extern void FlushMenuThemes();
}
