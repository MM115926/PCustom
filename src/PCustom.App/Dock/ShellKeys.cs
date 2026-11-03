using System.Runtime.InteropServices;
using PCustom.App.Diagnostics;

namespace PCustom.App.Dock;

/// <summary>
/// Opens shell surfaces that have no public API by sending their Windows shortcut. The events are
/// marked injected, which <see cref="WinKeyHook"/> ignores, so they never count as a Win-key tap.
/// </summary>
internal static class ShellKeys
{
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_S = 0x53;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    /// <summary>Windows Search, as Win+S opens it.</summary>
    public static void OpenSearch()
    {
        var inputs = new[]
        {
            Key(VK_LWIN, down: true), Key(VK_S, down: true), Key(VK_S, down: false), Key(VK_LWIN, down: false),
        };
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
            Log.Info($"dock: search shortcut not sent ({Marshal.GetLastWin32Error()})");
    }

    private static INPUT Key(ushort vk, bool down) =>
        new() { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = vk, dwFlags = down ? 0 : KEYEVENTF_KEYUP } };

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    // Sized like the union's largest member (MOUSEINPUT) so cbSize matches what SendInput expects.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public KEYBDINPUT ki;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);
}
