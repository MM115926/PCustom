using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Launcher;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Osd;

/// <summary>
/// The bottom-centre indicators (volume, brightness, lock keys, microphone) and notices (battery,
/// network, devices), each switched in the settings.
/// </summary>
internal sealed class OsdHost
{
    private readonly AppSettings _settings;
    private readonly AudioWatcher _audio;
    private readonly VolumeOsd _volume;
    private readonly BrightnessWatcher _brightness;
    private readonly BrightnessOsd _brightnessOsd;
    private readonly MicWatcher _mic;
    private readonly ToggleOsd _toggles = new();
    private readonly InfoOsd _info = new();
    private readonly LockKeyHook _hook;
    private readonly CameraWatcher _camera = new();
    private readonly BatteryWatcher _battery = new();
    private readonly NetworkWatcher _network;
    private readonly DeviceNotices _devices;
    private ShellMessages? _messages;

    public OsdHost(Dispatcher ui, AppSettings settings)
    {
        _settings = settings;
        _audio = new AudioWatcher(ui);
        _volume = new VolumeOsd(_audio);
        _audio.Changed += external =>
        {
            if (!Osd.Volume) return;
            if (external) HideNativeFlyout();
            _volume.Changed(external);
        };
        // Windows shows brightness in the same flyout as the volume.
        _brightness = new BrightnessWatcher(ui);
        _brightnessOsd = new BrightnessOsd(_brightness);
        _brightness.Changed += (level, external) =>
        {
            if (!Osd.Brightness) return;
            if (external) HideNativeFlyout();
            _brightnessOsd.Changed(level, external);
        };
        _mic = new MicWatcher(ui);
        _mic.MuteChanged += muted =>
        {
            Log.Info($"mic: {(muted ? "muted" : "on")}");
            if (Osd.Microphone) _toggles.Present("Micrófono", !muted);
        };
        _battery.Notice += (notice, percent, left) =>
        {
            if (!Osd.Battery || (notice != BatteryNotice.Low && Quiet.Now)) return;
            switch (notice)
            {
                case BatteryNotice.PluggedIn:
                    _info.Present("", "Cargando", $"{percent} %", percent);
                    break;
                case BatteryNotice.Unplugged:
                    _info.Present("", "Con batería", left is null ? $"{percent} %" : $"{percent} % · quedan {left}", percent);
                    break;
                case BatteryNotice.Low:
                    _info.Present("", "Batería baja", left is null ? $"{percent} %" : $"{percent} % · quedan {left}", percent, warn: true);
                    break;
                case BatteryNotice.Full:
                    _info.Present("", percent >= 100 ? "Batería cargada" : "Carga completada", $"{percent} % · puedes desenchufar", percent);
                    break;
            }
        };
        _network = new NetworkWatcher(ui);
        _network.Notice += (title, detail, bad) =>
        {
            if (!Osd.Network || Quiet.Now) return;
            var glyph = bad ? "" : title.Contains("Ethernet") ? "" : "";
            _info.Present(glyph, title, detail);
        };
        _devices = new DeviceNotices(ui);
        _devices.Notice += (glyph, title, detail, battery) =>
        {
            if (!Osd.Devices || Quiet.Now) return;
            _info.Present(glyph, title, battery is { } b ? $"{detail} · batería {b} %" : detail, battery, warn: battery <= 20);
        };
        AppHistory.WeekSummary += (title, detail) => Notify("", title, detail);
        _hook = new LockKeyHook(ui, (vk, on) =>
        {
            Log.Info($"lock key: {LockKeys.Name(vk)} {(on ? "on" : "off")}");
            if (Osd.LockKeys) _toggles.Present(LockKeys.Name(vk)!, on);
        });
    }

    private OsdSettings Osd => _settings.Osd;

    public void Start()
    {
        // A PCustom killed while Windows' flyout was hidden left it so; the watchdog may have missed it.
        NativeVolumeFlyout.RestoreFromGuard();
        _audio.Start();
        _brightness.Start();
        _mic.Start();
        _hook.Start();
        _camera.Start();
        _battery.Start();
        _network.Start();
        _devices.Start();
        _messages = new ShellMessages();
        _messages.MicHotkey += _mic.ToggleMute;
        _messages.DriveChanged += (letter, added) =>
        {
            if (Osd.Devices && !Quiet.Now) _devices.DriveChanged(letter, added);
        };
        Apply();
    }

    /// <summary>A short notice in the indicators' place (the weekly summary), unless something fills the screen.</summary>
    public void Notify(string glyph, string title, string? detail)
    {
        if (!Quiet.Now) _info.Present(glyph, title, detail, life: TimeSpan.FromSeconds(7));
    }

    /// <summary>Follows the switches in the settings.</summary>
    public void Apply()
    {
        SongToast.Enabled = Osd.SongPopup;
        Quiet.Enabled = Osd.QuietInFullscreen;
        DeviceUse.Configure(Osd.Microphone, Osd.Camera, _settings.Clock.Enabled);
        _messages?.SetMicHotkey(Osd.MicHotkey);
        if (!Osd.ReplacesSystemFlyout) NativeVolumeFlyout.Restore();
    }

    public void Stop()
    {
        NativeVolumeFlyout.Restore();
        _hook.Dispose();
        _audio.Dispose();
        _brightness.Dispose();
        _mic.Dispose();
        _camera.Dispose();
        _battery.Dispose();
        _network.Dispose();
        _devices.Dispose();
        _messages?.Dispose();
        _volume.Close();
        _info.Close();
        _brightnessOsd.Close();
        _toggles.Close();
    }

    private static void HideNativeFlyout()
    {
        Task.Run(async () =>
        {
            // The flyout fades in a little after the key; the first tries may find it not shown yet.
            foreach (var wait in new[] { 0, 100, 200, 300, 400 })
            {
                await Task.Delay(wait);
                if (NativeVolumeFlyout.Hide()) return;
            }
            NativeVolumeFlyout.LogCandidates();
        });
    }
}
