using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Shell;

namespace PCustom.App.Shell;

/// <summary>
/// Records the next key combination pressed anywhere, for the settings' hotkeys: a low-level
/// keyboard hook sees the Windows key too (no window here ever takes the focus). While it records,
/// the keys are kept from everything else, so Win does not open Start and the old hotkey does not
/// fire; the releases of those keys are kept back as well before the hook goes.
/// </summary>
internal sealed class HotkeyRecorder : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const uint VkEscape = 0x1B;
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(10);

    private readonly HookProc _proc;
    private readonly HashSet<uint> _held = new();
    private readonly DispatcherTimer _giveUp = new() { Interval = GiveUpAfter };
    private IntPtr _hook;
    private uint _modifiers;
    private bool _recording;
    private Action<HotkeyCombo?>? _done;

    public HotkeyRecorder()
    {
        _proc = Callback;
        _giveUp.Tick += (_, _) =>
        {
            Log.Info("hotkey recorder: gave up");
            Finish(null);
            Unhook();
        };
    }

    /// <summary>Calls <paramref name="done"/> with the combination, or null for Esc or after 10 s.</summary>
    public void Start(Action<HotkeyCombo?> done)
    {
        Unhook();
        _done = done;
        _modifiers = 0;
        _held.Clear();
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            Log.Info($"hotkey recorder: hook refused ({Marshal.GetLastWin32Error()})");
            done(null);
            return;
        }
        _recording = true;
        _giveUp.Start();
    }

    public void Cancel()
    {
        Finish(null);
        Unhook();
    }

    public void Dispose() => Cancel();

    // Runs inside Windows' input path: quick, and the result is handed over afterwards.
    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0) return CallNextHookEx(_hook, code, wParam, lParam);
        var vk = (uint)Marshal.ReadInt32(lParam);
        var message = (int)wParam;
        if (message is WM_KEYUP or WM_SYSKEYUP)
        {
            if (!_held.Remove(vk)) return CallNextHookEx(_hook, code, wParam, lParam);
            _modifiers &= ~HotkeyCombo.FlagOf(vk);
            // Done and every key it kept is up again: nothing left to hold back.
            if (!_recording && _held.Count == 0) Dispatcher.CurrentDispatcher.BeginInvoke(Unhook);
            return 1;
        }
        if (message is not (WM_KEYDOWN or WM_SYSKEYDOWN)) return CallNextHookEx(_hook, code, wParam, lParam);
        if (!_recording) return CallNextHookEx(_hook, code, wParam, lParam);
        _held.Add(vk);
        if (HotkeyCombo.IsModifierKey(vk))
        {
            _modifiers |= HotkeyCombo.FlagOf(vk);
            return 1;
        }
        var result = vk == VkEscape && _modifiers == 0 ? (HotkeyCombo?)null : new HotkeyCombo(_modifiers, vk);
        Finish(result);
        return 1;
    }

    private void Finish(HotkeyCombo? result)
    {
        if (!_recording) return;
        _recording = false;
        _giveUp.Stop();
        var done = _done;
        _done = null;
        if (done is not null) Dispatcher.CurrentDispatcher.BeginInvoke(() => done(result));
    }

    private void Unhook()
    {
        _giveUp.Stop();
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _held.Clear();
    }

    /// <summary>The keyboard's own name for a key ("Ñ", "´"), for the ones the combo cannot name.</summary>
    public static string? KeyName(uint vk)
    {
        var scan = MapVirtualKey(vk, 0);
        if (scan == 0) return null;
        var text = new StringBuilder(32);
        return GetKeyNameText((int)(scan << 16), text, text.Capacity) > 0 ? text.ToString() : null;
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetKeyNameText(int lParam, StringBuilder text, int size);
}
