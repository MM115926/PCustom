using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Search;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Search;

/// <summary>Registers the search shortcut and opens the search box with it.</summary>
internal sealed class SearchHost
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x5C01;
    private const uint ModNoRepeat = 0x4000;
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private HwndSource? _source;
    private HotkeyCombo? _registered;
    private SearchWindow? _window;
    private RateUpdater? _rates;

    public SearchHost(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        Current = this;
    }

    public static SearchHost? Current { get; private set; }

    /// <summary>Agent checks: opens the box with a query, or renders it to a PNG.</summary>
    public void Debug(string? query, bool snap)
    {
        if (query is not null)
        {
            Open();
            _window!.Type(query);
        }
        if (snap && _window is not null) DebugSnap.Save((System.Windows.FrameworkElement)_window.Content, "search");
    }

    /// <summary>What the shortcut is now ("Ctrl + Alt + Espacio"), or null when off.</summary>
    public static string? HotkeyName { get; private set; }

    /// <summary>Another program holds the chosen combination.</summary>
    public static bool HotkeyTaken { get; private set; }

    public static event Action? HotkeyChanged;

    public void Apply()
    {
        var on = _settings.Search.Enabled;
        var combo = HotkeyCombo.Parse(_settings.Search.HotkeyKeys) ?? SearchSettings.Default;
        if (on && _source is null)
        {
            _source = new HwndSource(new HwndSourceParameters("PCustom search hotkey") { ParentWindow = new IntPtr(-3) });
            _source.AddHook(WndProc);
            Dispatcher.CurrentDispatcher.InvokeAsync(SearchSources.Warm, DispatcherPriority.ApplicationIdle);
        }
        if (on && _registered != combo)
        {
            Unregister();
            if (RegisterHotKey(_source!.Handle, HotkeyId, combo.Modifiers | ModNoRepeat, combo.Key)) _registered = combo;
            Log.Info($"search: hotkey {(_registered is null ? "taken" : "registered")}");
        }
        if (!on)
        {
            Unregister();
            _source?.Dispose();
            _source = null;
            _window?.Close();
            _window = null;
        }
        HotkeyName = on && _registered is { } r ? r.Describe(PCustom.App.Shell.HotkeyRecorder.KeyName) : null;
        HotkeyTaken = on && _registered is null;
        HotkeyChanged?.Invoke();
        (_rates ??= new RateUpdater(_settings, _store)).Start();
    }

    public void Stop()
    {
        _rates?.Stop();
        Unregister();
        _source?.Dispose();
        _source = null;
        _window?.Close();
    }

    /// <summary>Opens the search box (also from a debug flag).</summary>
    public void Open()
    {
        _window ??= new SearchWindow(_settings, _store);
        _window.Present();
    }

    private void Unregister()
    {
        if (_registered is null || _source is null) return;
        UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = null;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam == HotkeyId)
        {
            handled = true;
            if (_window is { IsVisible: true }) _window.Hide();
            else Open();
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
