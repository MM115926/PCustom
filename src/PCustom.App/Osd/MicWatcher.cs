using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using PCustom.App.Diagnostics;

namespace PCustom.App.Osd;

/// <summary>
/// The default microphone: its mute state (from Windows' change notifications) and the apps
/// recording from it right now (its audio sessions, checked every couple of seconds).
/// </summary>
internal sealed class MicWatcher : IMMNotificationClient, IDisposable
{
    private readonly Dispatcher _ui;
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private AudioEndpointVolume? _volume;
    private bool? _muted;

    public MicWatcher(Dispatcher ui)
    {
        _ui = ui;
        _poll.Tick += (_, _) => ReadUse();
    }

    /// <summary>Raised on the UI thread when the microphone is muted or unmuted (true: muted).</summary>
    public event Action<bool>? MuteChanged;

    public void Start()
    {
        try
        {
            _enumerator = new MMDeviceEnumerator();
            _enumerator.RegisterEndpointNotificationCallback(this);
        }
        catch (COMException ex)
        {
            Log.Error("mic: device list", ex);
            return;
        }
        Attach();
        _poll.Start();
        ReadUse();
    }

    public void Dispose()
    {
        _poll.Stop();
        Detach();
        try
        {
            _enumerator?.UnregisterEndpointNotificationCallback(this);
        }
        catch (COMException)
        {
        }
        _enumerator?.Dispose();
        _enumerator = null;
        DeviceUse.SetMicrophone(Array.Empty<string>());
    }

    private void Attach()
    {
        Detach();
        if (_enumerator is null) return;
        try
        {
            if (!_enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)) return;
            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            _volume = _device.AudioEndpointVolume;
            _muted = _volume.Mute;
            _volume.OnVolumeNotification += OnVolume;
            Log.Info($"mic: following {_device.FriendlyName}");
        }
        catch (COMException ex)
        {
            Log.Error("mic: default device", ex);
            Detach();
        }
    }

    private void Detach()
    {
        if (_volume is not null) _volume.OnVolumeNotification -= OnVolume;
        _volume = null;
        _device?.Dispose();
        _device = null;
    }

    // Raised on a Windows audio thread, for level changes too: only a change of mute counts.
    private void OnVolume(AudioVolumeNotificationData data)
    {
        var muted = data.Muted;
        _ui.BeginInvoke(() =>
        {
            if (_muted == muted) return;
            _muted = muted;
            MuteChanged?.Invoke(muted);
        });
    }

    private void ReadUse() =>
        DeviceUse.SetMicrophone(AudioWatcher.ReadApps(_device).Where(a => a.Active).Select(a => a.Id.Name).ToList());

    /// <summary>Mutes or unmutes the microphone (the hotkey); Windows' notification then shows it.</summary>
    public void ToggleMute()
    {
        if (_volume is null) return;
        try
        {
            _volume.Mute = !_volume.Mute;
        }
        catch (COMException ex)
        {
            Log.Error("mic: mute", ex);
        }
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Capture && role == Role.Communications) _ui.BeginInvoke(Attach);
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) { }
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) { }
    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
}
