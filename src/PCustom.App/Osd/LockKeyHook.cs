using System.Runtime.InteropServices;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Shell;

namespace PCustom.App.Osd;

/// <summary>
/// Watches Caps Lock, Num Lock and Scroll Lock through a low-level keyboard hook (nothing is
/// swallowed). The toggle flips while the key goes down, after the hook runs, so the state is read
/// a moment later.
/// </summary>
internal sealed class LockKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYUP = 0x0105;

    private readonly Action<int, bool> _changed;
    private readonly HookProc _proc;
    private readonly Dispatcher _ui;
    // Held keys repeat their key-down; only the first press of each counts.
    private readonly HashSet<int> _held = new();
    private IntPtr _hook;

    public LockKeyHook(Dispatcher ui, Action<int, bool> changed)
    {
        _ui = ui;
        _changed = changed;
        _proc = Callback;
    }

    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Log.Info($"lock keys: hook refused ({Marshal.GetLastWin32Error()})");
    }

    public void Dispose()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var vk = Marshal.ReadInt32(lParam);
            var message = (int)wParam;
            if (LockKeys.Name(vk) is not null)
            {
                if (message is WM_KEYDOWN or WM_SYSKEYDOWN && _held.Add(vk))
                    _ui.BeginInvoke(DispatcherPriority.Background, () => Report(vk));
                else if (message is WM_KEYUP or WM_SYSKEYUP)
                    _held.Remove(vk);
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private void Report(int vk)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal, _ui) { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _changed(vk, (GetKeyState(vk) & 1) != 0);
        };
        timer.Start();
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
