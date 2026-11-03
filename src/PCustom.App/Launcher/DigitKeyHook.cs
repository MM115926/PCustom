using System.Runtime.InteropServices;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;

namespace PCustom.App.Launcher;

/// <summary>
/// Catches the digit keys 1-9 (top row or keypad, no modifier) through a low-level keyboard hook:
/// the launcher never takes the keyboard focus, so it cannot get them otherwise. Installed only
/// while the menu is open; a digit the handler declines reaches the app in front untouched.
/// </summary>
internal sealed class DigitKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;

    private readonly Func<int, bool> _onDigit;
    private readonly HookProc _proc;
    private readonly HashSet<uint> _swallowed = new();
    private IntPtr _hook;

    public DigitKeyHook(Func<int, bool> onDigit)
    {
        _onDigit = onDigit;
        _proc = Callback;
    }

    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Log.Info($"launcher: keyboard hook refused ({Marshal.GetLastWin32Error()})");
    }

    public void Stop()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _swallowed.Clear();
    }

    public void Dispose() => Stop();

    // Runs on the UI thread inside Windows' input path: it must answer quickly.
    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var vk = (uint)Marshal.ReadInt32(lParam);
            var message = (int)wParam;
            if (message == WM_KEYDOWN && Digit(vk) is var digit and > 0 && !ModifierDown() && _onDigit(digit))
            {
                _swallowed.Add(vk);
                return 1;
            }
            // The release of a digit that was used is kept from the app too.
            if (message == WM_KEYUP && _swallowed.Remove(vk)) return 1;
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private static int Digit(uint vk) => vk switch
    {
        >= 0x31 and <= 0x39 => (int)vk - 0x30,
        >= 0x61 and <= 0x69 => (int)vk - 0x60,
        _ => 0,
    };

    private static bool ModifierDown() =>
        Down(0x10) || Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C);

    private static bool Down(int vk) => (TaskbarNative.GetAsyncKeyState(vk) & 0x8000) != 0;

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
