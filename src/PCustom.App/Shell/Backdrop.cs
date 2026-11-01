using System.Runtime.InteropServices;
using PCustom.App.Interop;

namespace PCustom.App.Shell;

internal enum BackdropKind { DwmAcrylic, AccentAcrylic }

internal static class Backdrop
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMSBT_TRANSIENTWINDOW = 3;
    private const int WCA_ACCENT_POLICY = 19;
    private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

    public const int CornerRound = 2;
    public const int CornerRoundSmall = 3;

    public static void Apply(IntPtr hwnd, BackdropKind kind)
    {
        var dark = 1;
        Native.DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        if (kind == BackdropKind.DwmAcrylic)
        {
            var margins = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);
            var type = DWMSBT_TRANSIENTWINDOW;
            Native.DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
            return;
        }

        // Undocumented accent policy: unlike DWM system backdrops it does not fall back to a flat
        // color when the window is inactive, and this window is never activated.
        var accent = new Native.AccentPolicy
        {
            AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
            GradientColor = 0x99282420, // ABGR: alpha 0x99, rgb(32,36,40)
        };
        var size = Marshal.SizeOf(accent);
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new Native.WindowCompositionAttributeData
            {
                Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size,
            };
            Native.SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public static void SetCorners(IntPtr hwnd, int preference) =>
        Native.DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
}
