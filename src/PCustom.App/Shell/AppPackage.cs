using System.Runtime.InteropServices;
using System.Text;

namespace PCustom.App.Shell;

/// <summary>
/// Whether PCustom runs from its MSIX package or from a plain per-user folder (the installer's
/// choice when it cannot trust the package's signature without administrator rights). Only the
/// package gives the startup task, the app alias and the right to read other apps' notifications.
/// </summary>
internal static class AppPackage
{
    private const int NoPackage = 15700; // APPMODEL_ERROR_NO_PACKAGE

    public static bool IsPackaged { get; } = Check();

    private static bool Check()
    {
        var length = 0;
        var name = new StringBuilder(0);
        return GetCurrentPackageFullName(ref length, name) != NoPackage;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, StringBuilder? packageFullName);
}
