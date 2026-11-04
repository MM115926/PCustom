using System.Diagnostics;
using System.Runtime.InteropServices;
using PCustom.App.Diagnostics;
using PCustom.Core.Dock;

namespace PCustom.App.Dock;

/// <summary>
/// Low-level keyboard hook that turns a Windows-key tap into <see cref="Tapped"/> instead of Start.
/// Chords (Win+E, Win+L...) are untouched. Installed on the UI thread, which pumps messages; the
/// callback only does constant work, so Windows does not time the hook out. If this process dies
/// the hook goes with it and the Windows key opens Start again.
/// </summary>
internal sealed class WinKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int LLKHF_INJECTED = 0x10;
    private const int VK_ESCAPE = 0x1B;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private readonly WinKeyTap _tap = new();
    private readonly HookProc _proc;
    private IntPtr _hook;

    public WinKeyHook()
    {
        _proc = Callback; // kept alive in a field: the native side holds only a function pointer
        using var module = Process.GetCurrentProcess().MainModule;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module?.ModuleName), 0);
        if (_hook == IntPtr.Zero) Log.Info($"win key hook: install failed ({Marshal.GetLastWin32Error()})");
        else Log.Info("win key hook: installed");
    }

    /// <summary>The Windows key was tapped alone; Start was suppressed.</summary>
    public event Action? Tapped;

    /// <summary>Escape was pressed (passed on to the foreground app as usual).</summary>
    public event Action? Escape;

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var msg = (int)wParam;
            var down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            if (down || msg is WM_KEYUP or WM_SYSKEYUP)
            {
                var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                var injected = (data.flags & LLKHF_INJECTED) != 0;
                if (_tap.OnKey((int)data.vkCode, down, injected) == WinKeyAction.MaskAndShow)
                {
                    // Sent while Win is still down, so the release that follows ends a "chord".
                    SendMask();
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Tapped?.Invoke());
                }
                else if (down && !injected && data.vkCode == VK_ESCAPE)
                {
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Escape?.Invoke());
                }
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private static void SendMask()
    {
        var inputs = new[]
        {
            new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = WinKeyTap.VkMask } },
            new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = WinKeyTap.VkMask, dwFlags = KEYEVENTF_KEYUP } },
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public void Dispose()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        Log.Info("win key hook: removed");
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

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
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
