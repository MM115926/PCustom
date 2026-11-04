using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.App.Shell;
using PCustom.Core.Shell;
using Windows.Devices.Enumeration;
using Windows.Devices.Enumeration.Pnp;
using Windows.Networking.Connectivity;

namespace PCustom.App.Osd;

/// <summary>The pop-ups nobody asked for stay away while a game, a film or a presentation fills the screen.</summary>
internal static class Quiet
{
    public static bool Enabled { get; set; } = true;

    public static bool Now
    {
        get
        {
            if (!Enabled) return false;
            Native.SHQueryUserNotificationState(out var state);
            return FullscreenPolicy.ShouldHide(ForegroundReader.Read(), ForegroundReader.Primary().Monitor, state);
        }
    }
}

/// <summary>
/// A hidden top-level window for what Windows only tells windows: global hotkeys and drives coming
/// and going (a message-only window misses the drive broadcasts).
/// </summary>
internal sealed class ShellMessages : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVICEARRIVAL = 0x8000;
    private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private const int DBT_DEVTYP_VOLUME = 2;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int MicHotkeyId = 1;
    private const int TopmostHotkeyId = 2;

    private readonly HwndSource _source;

    public ShellMessages()
    {
        _source = new HwndSource(new HwndSourceParameters("PCustom shell messages")
        {
            Width = 0, Height = 0, PositionX = -32000, PositionY = -32000, WindowStyle = 0,
            ExtendedWindowStyle = (int)Native.WS_EX_TOOLWINDOW,
        });
        _source.AddHook(WndProc);
    }

    /// <summary>The microphone hotkey was pressed.</summary>
    public event Action? MicHotkey;

    /// <summary>The "always in front" hotkey was pressed.</summary>
    public event Action? TopmostHotkey;

    /// <summary>A drive was added (true) or removed, by letter.</summary>
    public event Action<char, bool>? DriveChanged;

    // Tried in order when none was chosen: other apps (keyboard utilities, Windows itself) often hold the first ones.
    private static readonly HotkeyCombo[] MicCombos =
    {
        new(HotkeyCombo.Win | HotkeyCombo.Shift, 'A'),
        new(HotkeyCombo.Win | HotkeyCombo.Alt, 'M'),
        new(HotkeyCombo.Win | HotkeyCombo.Alt, 'A'),
    };

    private static readonly HotkeyCombo[] TopmostCombos =
    {
        new(HotkeyCombo.Win | HotkeyCombo.Control, 'T'),
        new(HotkeyCombo.Win | HotkeyCombo.Alt, 'T'),
        new(HotkeyCombo.Win | HotkeyCombo.Control | HotkeyCombo.Alt, 'T'),
    };

    private readonly Slot _mic = new(MicHotkeyId, "mic", MicCombos);
    private readonly Slot _topmost = new(TopmostHotkeyId, "topmost", TopmostCombos);

    /// <summary>The microphone hotkey in use, for the settings; null while off or taken.</summary>
    public static string? MicHotkeyName { get; private set; }

    /// <summary>The "always in front" hotkey in use; null while off or taken.</summary>
    public static string? TopmostHotkeyName { get; private set; }

    /// <summary>On, but its combination (the chosen one, or every default) belongs to another app.</summary>
    public static bool MicHotkeyTaken { get; private set; }

    public static bool TopmostHotkeyTaken { get; private set; }

    /// <param name="chosen">The combination picked in the settings; null for the first free default.</param>
    public void SetMicHotkey(bool on, HotkeyCombo? chosen = null)
    {
        Set(_mic, on, chosen);
        MicHotkeyName = _mic.Name;
        MicHotkeyTaken = on && _mic.Active is null;
    }

    public void SetTopmostHotkey(bool on, HotkeyCombo? chosen = null)
    {
        Set(_topmost, on, chosen);
        TopmostHotkeyName = _topmost.Name;
        TopmostHotkeyTaken = on && _topmost.Active is null;
    }

    private void Set(Slot slot, bool on, HotkeyCombo? chosen)
    {
        if (on == slot.On && chosen == slot.Chosen) return;
        if (slot.Active is not null) UnregisterHotKey(_source.Handle, slot.Id);
        slot.Active = null;
        slot.On = on;
        slot.Chosen = chosen;
        if (!on) return;
        foreach (var combo in chosen is { } c ? new[] { c } : slot.Defaults)
        {
            if (!RegisterHotKey(_source.Handle, slot.Id, combo.Modifiers | MOD_NOREPEAT, combo.Key)) continue;
            slot.Active = combo;
            break;
        }
        Log.Info(slot.Active is not null ? $"{slot.Log}: hotkey {slot.Name}" : $"{slot.Log}: hotkey taken ({(chosen is null ? "every default" : "chosen")})");
    }

    private sealed class Slot(int id, string log, HotkeyCombo[] defaults)
    {
        public int Id { get; } = id;
        public string Log { get; } = log;
        public HotkeyCombo[] Defaults { get; } = defaults;
        public bool On { get; set; }
        public HotkeyCombo? Chosen { get; set; }
        public HotkeyCombo? Active { get; set; }
        public string? Name => Active?.Describe(HotkeyRecorder.KeyName);
    }

    public void Dispose()
    {
        SetMicHotkey(false);
        SetTopmostHotkey(false);
        _source.Dispose();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam == MicHotkeyId)
        {
            MicHotkey?.Invoke();
            handled = true;
        }
        else if (msg == WM_HOTKEY && wParam == TopmostHotkeyId)
        {
            TopmostHotkey?.Invoke();
            handled = true;
        }
        else if (msg == WM_DEVICECHANGE && (int)wParam is DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE && lParam != IntPtr.Zero
                 && Marshal.ReadInt32(lParam, 4) == DBT_DEVTYP_VOLUME)
        {
            // DEV_BROADCAST_VOLUME: size, device type, reserved, then the mask of drive letters.
            var mask = Marshal.ReadInt32(lParam, 12);
            for (var i = 0; i < 26; i++)
            {
                if ((mask & (1 << i)) != 0) DriveChanged?.Invoke((char)('A' + i), (int)wParam == DBT_DEVICEARRIVAL);
            }
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}

/// <summary>The charger and the battery level, checked every few seconds.</summary>
internal sealed class BatteryWatcher : IDisposable
{
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly BatteryAlerts _alerts = new();

    public BatteryWatcher() => _poll.Tick += (_, _) => Read();

    /// <summary>What happened, the level and the time left on battery (null while unknown).</summary>
    public event Action<BatteryNotice, int, string?>? Notice;

    public void Start()
    {
        if (!Native.GetSystemPowerStatus(out var s) || s.BatteryFlag == 128 || s.BatteryFlag == 255) return;
        _poll.Start();
        Read();
    }

    public void Dispose() => _poll.Stop();

    private void Read()
    {
        if (!Native.GetSystemPowerStatus(out var s) || s.BatteryLifePercent > 100) return;
        var notice = _alerts.Next(s.ACLineStatus == 1, (s.BatteryFlag & 8) != 0, s.BatteryLifePercent);
        if (notice == BatteryNotice.None) return;
        Log.Info($"battery: {notice} at {s.BatteryLifePercent} %");
        Notice?.Invoke(notice, s.BatteryLifePercent, BatteryAlerts.TimeLeft(s.BatteryLifeTime));
    }
}

/// <summary>The network in use and whether it reaches the internet, from Windows' own connectivity checks.</summary>
internal sealed class NetworkWatcher : IDisposable
{
    private readonly Dispatcher _ui;
    // Switching networks raises a burst of changes, some half-way: the state is read once it settles.
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromSeconds(3) };
    private NetworkState? _state;

    public NetworkWatcher(Dispatcher ui)
    {
        _ui = ui;
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            Read();
        };
    }

    public event Action<string, string?, bool>? Notice;

    public void Start()
    {
        _state = ReadState();
        NetworkInformation.NetworkStatusChanged += OnChanged;
    }

    public void Dispose()
    {
        NetworkInformation.NetworkStatusChanged -= OnChanged;
        _settle.Stop();
    }

    private void OnChanged(object sender) => _ui.BeginInvoke(() =>
    {
        _settle.Stop();
        _settle.Start();
    });

    private void Read()
    {
        var now = ReadState();
        if (now is null) return;
        var notice = NetworkNotices.Describe(_state, now);
        _state = now;
        if (notice is not { } n) return;
        Log.Info($"network: {n.Title}");
        Notice?.Invoke(n.Title, n.Detail, n.Bad);
    }

    private static NetworkState? ReadState()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile is null) return new NetworkState(false, false, false, null);
            var level = profile.GetNetworkConnectivityLevel();
            var wifi = profile.IsWlanConnectionProfile;
            var name = wifi ? profile.WlanConnectionProfileDetails?.GetConnectedSsid() : profile.ProfileName;
            return new NetworkState(level != NetworkConnectivityLevel.None,
                level == NetworkConnectivityLevel.InternetAccess, wifi, string.IsNullOrWhiteSpace(name) ? null : name);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            Log.Error("network: state", ex);
            return null;
        }
    }
}

/// <summary>
/// Bluetooth devices connecting and disconnecting (with their battery when they report it) and
/// drives plugged in or out.
/// </summary>
internal sealed class DeviceNotices : IDisposable
{
    private const string Classic = "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}";
    private const string LowEnergy = "{bb7bb05e-5972-42b5-94fc-76eaa7084d49}";
    private const string Connected = "System.Devices.Aep.IsConnected";
    private const string Container = "System.Devices.Aep.ContainerId";
    private const string BatteryLevel = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    // A device seen over both Bluetooth kinds connects twice: the second within this time is the same.
    private static readonly TimeSpan Echo = TimeSpan.FromSeconds(4);

    private readonly Dispatcher _ui;
    private readonly Dictionary<string, (string Name, bool Connected, Guid? Container)> _devices = new();
    private readonly Dictionary<string, DateTime> _lastShown = new(StringComparer.CurrentCultureIgnoreCase);
    private DeviceWatcher? _watcher;
    private bool _ready;

    public DeviceNotices(Dispatcher ui) => _ui = ui;

    /// <summary>Glyph, title, detail and battery percent (null when unknown).</summary>
    public event Action<string, string, string?, int?>? Notice;

    public void Start()
    {
        try
        {
            _watcher = DeviceInformation.CreateWatcher(
                $"System.Devices.Aep.ProtocolId:=\"{Classic}\" OR System.Devices.Aep.ProtocolId:=\"{LowEnergy}\"",
                new[] { Connected, Container }, DeviceInformationKind.AssociationEndpoint);
            _watcher.Added += (_, d) => _ui.BeginInvoke(() => Added(d));
            _watcher.Updated += (_, u) => _ui.BeginInvoke(() => Updated(u));
            _watcher.Removed += (_, u) => _ui.BeginInvoke(() => _devices.Remove(u.Id));
            _watcher.EnumerationCompleted += (_, _) => _ui.BeginInvoke(() => _ready = true);
            _watcher.Start();
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or UnauthorizedAccessException)
        {
            Log.Error("devices: bluetooth watcher", ex);
        }
    }

    public void Dispose()
    {
        try
        {
            if (_watcher?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) _watcher.Stop();
        }
        catch (InvalidOperationException)
        {
        }
        _watcher = null;
    }

    public void DriveChanged(char letter, bool added)
    {
        var root = $"{letter}:\\";
        if (!added)
        {
            Show("", "USB desconectado", $"Unidad {letter}:", null);
            return;
        }
        string? label = null;
        try
        {
            var drive = new DriveInfo(root);
            if (drive.IsReady) label = drive.VolumeLabel;
        }
        catch (IOException)
        {
        }
        Show("", "USB conectado", string.IsNullOrWhiteSpace(label) ? $"Unidad {letter}:" : $"{label} ({letter}:)", null);
    }

    private void Added(DeviceInformation d)
    {
        var connected = d.Properties.TryGetValue(Connected, out var c) && c is true;
        var container = d.Properties.TryGetValue(Container, out var g) && g is Guid id ? id : (Guid?)null;
        _devices[d.Id] = (d.Name, connected, container);
        // Found while listing what is there already: no news.
        if (_ready && connected) _ = Connect(d.Name, container);
    }

    private void Updated(DeviceInformationUpdate u)
    {
        if (!_devices.TryGetValue(u.Id, out var known)) return;
        if (!u.Properties.TryGetValue(Connected, out var c) || c is not bool connected || connected == known.Connected) return;
        _devices[u.Id] = (known.Name, connected, known.Container);
        if (!_ready || string.IsNullOrWhiteSpace(known.Name)) return;
        if (connected) _ = Connect(known.Name, known.Container);
        else if (!Recently("-" + known.Name)) Show("", known.Name, "Desconectado", null);
    }

    // The battery level shows up a moment after the connection.
    private async Task Connect(string name, Guid? container)
    {
        if (string.IsNullOrWhiteSpace(name) || Recently(name)) return;
        _lastShown.Remove("-" + name);
        int? battery = null;
        if (container is { } id)
        {
            await Task.Delay(1500);
            battery = await Battery(id);
        }
        Show("", name, "Conectado", battery);
    }

    private static async Task<int?> Battery(Guid container)
    {
        try
        {
            var found = await PnpObject.FindAllAsync(PnpObjectType.Device, new[] { BatteryLevel },
                $"System.Devices.ContainerId:=\"{{{container}}}\"");
            foreach (var o in found)
            {
                if (o.Properties.TryGetValue(BatteryLevel, out var v) && v is byte level) return level;
            }
        }
        catch (Exception ex) when (ex is COMException or ArgumentException)
        {
            Log.Error("devices: battery", ex);
        }
        return null;
    }

    private bool Recently(string name)
    {
        var now = DateTime.UtcNow;
        if (_lastShown.TryGetValue(name, out var at) && now - at < Echo) return true;
        _lastShown[name] = now;
        return false;
    }

    private void Show(string glyph, string title, string? detail, int? battery)
    {
        Log.Info($"devices: {detail} {(battery is { } b ? $"battery {b} %" : "")}");
        Notice?.Invoke(glyph, title, detail, battery);
    }
}

/// <summary>Keeps the window in front above all others, or lets it go back (the hotkey).</summary>
internal static class AlwaysOnTop
{
    private const long WS_EX_TOPMOST = 0x00000008L;
    private static readonly IntPtr Topmost = new(-1);
    private static readonly IntPtr NotTopmost = new(-2);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;

    /// <summary>Toggles the foreground window: true when it is now on top; null for the desktop or PCustom itself.</summary>
    public static bool? Toggle()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        var cls = new System.Text.StringBuilder(64);
        Native.GetClassName(hwnd, cls, cls.Capacity);
        if (pid == Environment.ProcessId || cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return null;
        var on = ((long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE) & WS_EX_TOPMOST) == 0;
        Native.SetWindowPos(hwnd, on ? Topmost : NotTopmost, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | Native.SWP_NOACTIVATE);
        return on;
    }
}

/// <summary>The NVIDIA GPU's temperature, checked every few seconds; raised once when it stays too hot.</summary>
internal sealed class HeatWatcher : IDisposable
{
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly PCustom.App.Modules.PcStats.NvidiaGpu _gpu = new();
    private readonly HeatAlert _alert = new();

    public HeatWatcher() => _poll.Tick += (_, _) => Read();

    /// <summary>The temperature reached, in °C.</summary>
    public event Action<int>? Hot;

    public void Start() => _poll.Start();

    public void Dispose()
    {
        _poll.Stop();
        _gpu.Dispose();
    }

    private void Read()
    {
        if (_gpu.Read() is not { } g)
        {
            // No NVIDIA GPU or driver: nothing to watch.
            _poll.Stop();
            return;
        }
        if (g.TemperatureC == 0 || !_alert.Next((int)g.TemperatureC, DateTimeOffset.Now)) return;
        Log.Info($"heat: GPU at {g.TemperatureC} °C");
        Hot?.Invoke((int)g.TemperatureC);
    }
}

/// <summary>Files that finish downloading into the Downloads folder.</summary>
internal sealed class DownloadWatcher : IDisposable
{
    private readonly Dispatcher _ui;
    private readonly Dictionary<string, DateTime> _shown = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;

    public DownloadWatcher(Dispatcher ui) => _ui = ui;

    /// <summary>The full path of the finished file.</summary>
    public event Action<string>? Finished;

    public void Start()
    {
        var folder = DownloadsFolder();
        if (folder is null || !Directory.Exists(folder)) return;
        try
        {
            _watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
            // Browsers write "x.crdownload" and rename it when done; other tools create the file directly.
            _watcher.Renamed += (_, e) => Seen(e.FullPath);
            _watcher.Created += (_, e) => Seen(e.FullPath);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Log.Error("downloads: watcher", ex);
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    // Raised on a thread-pool thread; the file must still be there a moment later (not a temporary).
    private void Seen(string path)
    {
        if (!Downloads.IsFinished(Path.GetFileName(path))) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(1500);
            if (!File.Exists(path)) return;
            _ = _ui.BeginInvoke(() =>
            {
                var now = DateTime.UtcNow;
                if (_shown.TryGetValue(path, out var at) && now - at < TimeSpan.FromSeconds(30)) return;
                _shown[path] = now;
                Finished?.Invoke(path);
            });
        });
    }

    private static string? DownloadsFolder()
    {
        var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        if (SHGetKnownFolderPath(downloads, 0, IntPtr.Zero, out var path) != 0) return null;
        try
        {
            return Marshal.PtrToStringUni(path);
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}

/// <summary>The system drive's free space, checked now and then; raised once a day while it is low.</summary>
internal sealed class DiskWatcher : IDisposable
{
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMinutes(10) };
    private readonly DispatcherTimer _first = new() { Interval = TimeSpan.FromMinutes(1) };
    private DateTime _warnedOn = DateTime.MinValue;

    public DiskWatcher()
    {
        _poll.Tick += (_, _) => Read();
        // A little after start, not among everything else starting.
        _first.Tick += (_, _) =>
        {
            _first.Stop();
            Read();
        };
    }

    /// <summary>The drive ("C:") and the space left, in bytes.</summary>
    public event Action<string, long>? Low;

    public void Start()
    {
        _poll.Start();
        _first.Start();
    }

    public void Dispose()
    {
        _poll.Stop();
        _first.Stop();
    }

    private void Read()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory)!;
            var drive = new DriveInfo(root);
            if (!drive.IsReady || !DiskSpace.IsLow(drive.AvailableFreeSpace, drive.TotalSize)) return;
            if (_warnedOn == DateTime.Today) return;
            _warnedOn = DateTime.Today;
            Log.Info($"disk: {root} low, {DiskSpace.Gigabytes(drive.AvailableFreeSpace)} left");
            Low?.Invoke(root.TrimEnd(Path.DirectorySeparatorChar), drive.AvailableFreeSpace);
        }
        catch (IOException ex)
        {
            Log.Error("disk: free space", ex);
        }
    }
}

/// <summary>Raised after 20 minutes at the screen without a pause (see <see cref="EyeBreak"/>).</summary>
internal sealed class EyeBreakWatcher : IDisposable
{
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly EyeBreak _rule = new();

    public EyeBreakWatcher() => _poll.Tick += (_, _) => Read();

    public event Action? Due;

    public void Start() => _poll.Start();

    public void Dispose() => _poll.Stop();

    private void Read()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        var idle = GetLastInputInfo(ref info)
            ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime))
            : TimeSpan.Zero;
        if (_rule.Next(DateTimeOffset.Now, idle)) Due?.Invoke();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
}
