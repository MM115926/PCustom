using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Launcher;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Osd;

/// <summary>The bottom-centre indicators (volume, brightness, lock keys, microphone), each switched in the settings.</summary>
internal sealed class OsdHost
{
    private readonly AppSettings _settings;
    private readonly AudioWatcher _audio;
    private readonly VolumeOsd _volume;
    private readonly BrightnessWatcher _brightness;
    private readonly BrightnessOsd _brightnessOsd;
    private readonly MicWatcher _mic;
    private readonly ToggleOsd _toggles = new();
    private readonly LockKeyHook _hook;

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
        Apply();
    }

    /// <summary>Follows the switches in the settings.</summary>
    public void Apply()
    {
        SongToast.Enabled = Osd.SongPopup;
        MicWatcher.ShowInDock = Osd.Microphone;
        if (!Osd.ReplacesSystemFlyout) NativeVolumeFlyout.Restore();
    }

    public void Stop()
    {
        NativeVolumeFlyout.Restore();
        _hook.Dispose();
        _audio.Dispose();
        _brightness.Dispose();
        _mic.Dispose();
        _volume.Close();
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
