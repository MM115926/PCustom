using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using PCustom.App.Diagnostics;
using PCustom.App.Launcher;
using PCustom.Core.Shell;

namespace PCustom.App.Osd;

/// <summary>One program in the mixer, with all its audio sessions (Chrome plays from several).</summary>
internal sealed class AppAudio
{
    public AppAudio(AppVolumeKey id) => Id = id;

    public AppVolumeKey Id { get; }
    public List<SimpleAudioVolume> Sessions { get; } = new();
    /// <summary>Some session is streaming right now (sound playing, or the microphone open).</summary>
    public bool Active { get; set; }

    public float Level => Sessions.Count > 0 ? Sessions[0].Volume : 0;
    public bool Muted => Sessions.Count > 0 && Sessions.All(s => s.Mute);

    public void SetLevel(float level)
    {
        foreach (var s in Sessions) s.Volume = level;
    }

    public void SetMuted(bool muted)
    {
        foreach (var s in Sessions) s.Mute = muted;
    }
}

/// <summary>
/// The default output device's volume, followed through Windows' own change notifications (the
/// volume keys, the flyout, any app), and the per-app volumes of its audio sessions.
/// </summary>
internal sealed class AudioWatcher : IMMNotificationClient, IDisposable
{
    // Marks the changes PCustom makes itself, so they do not pop the indicator up again.
    private static readonly Guid Ours = Guid.NewGuid();

    private readonly Dispatcher _ui;
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private AudioEndpointVolume? _volume;

    public AudioWatcher(Dispatcher ui) => _ui = ui;

    /// <summary>Raised on the UI thread; true when the change came from outside PCustom (keys, other apps).</summary>
    public event Action<bool>? Changed;

    public bool Available => _volume is not null;
    public float Level => _volume?.MasterVolumeLevelScalar ?? 0;
    public bool Muted => _volume?.Mute ?? false;

    public void Start()
    {
        try
        {
            _enumerator = new MMDeviceEnumerator();
            _enumerator.RegisterEndpointNotificationCallback(this);
        }
        catch (COMException ex)
        {
            Log.Error("audio: device list", ex);
            return;
        }
        Attach();
    }

    public void SetLevel(float level)
    {
        if (_volume is null) return;
        _volume.MasterVolumeLevelScalar = Math.Clamp(level, 0f, 1f);
        if (level > 0 && _volume.Mute) _volume.Mute = false;
    }

    public void SetMuted(bool muted)
    {
        if (_volume is not null) _volume.Mute = muted;
    }

    /// <summary>The speakers and headphones that can play now, the default one marked.</summary>
    public List<(string Id, string Name, bool Default)> Outputs()
    {
        var list = new List<(string, string, bool)>();
        if (_enumerator is null) return list;
        try
        {
            var current = _device?.ID;
            foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (d) list.Add((d.ID, d.FriendlyName, d.ID == current));
            }
        }
        catch (COMException ex)
        {
            Log.Error("audio: outputs", ex);
        }
        return list.OrderBy(o => o.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Makes <paramref name="id"/> the output for everything (apps, calls); the watcher then follows it.</summary>
    public static void SetOutput(string id)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            try
            {
                foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications })
                    Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role));
            }
            finally
            {
                Marshal.ReleaseComObject(policy);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Error("audio: set output", ex);
        }
    }

    // Windows' own sound settings choose the default device through this undocumented interface (the
    // one EarTrumpet and SoundSwitch use); only its slot order matters, the other methods are unused.
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient
    {
    }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, Role role);
    }

    /// <summary>The programs with an audio session on the device, by name, system sounds last.</summary>
    public List<AppAudio> Apps() => ReadApps(_device);

    /// <summary>The programs with an audio session on <paramref name="device"/> (output or input).</summary>
    public static List<AppAudio> ReadApps(MMDevice? device)
    {
        var apps = new Dictionary<string, AppAudio>(StringComparer.OrdinalIgnoreCase);
        if (device is null) return new();
        try
        {
            var manager = device.AudioSessionManager;
            manager.RefreshSessions();
            var sessions = manager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                var s = sessions[i];
                if (s.State == AudioSessionState.AudioSessionStateExpired) continue;
                var system = s.IsSystemSoundsSession;
                var pid = s.GetProcessID;
                if (!system && pid == Environment.ProcessId) continue;
                var exe = system ? null : AppWindows.ExePath(pid);
                // The program has gone; its session lingers until Windows drops it.
                if (!system && exe is null) continue;
                var id = AppVolumes.Identify(system, s.DisplayName, exe, Description(exe));
                if (!apps.TryGetValue(id.Key, out var app))
                {
                    app = new AppAudio(id);
                    apps[id.Key] = app;
                }
                app.Sessions.Add(s.SimpleAudioVolume);
                if (s.State == AudioSessionState.AudioSessionStateActive) app.Active = true;
            }
        }
        catch (COMException ex)
        {
            Log.Error("audio: sessions", ex);
        }
        return apps.Values
            .OrderBy(a => a.Id.Key == AppVolumes.SystemKey)
            .ThenBy(a => a.Id.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public void Dispose()
    {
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
    }

    private void Attach()
    {
        Detach();
        if (_enumerator is null) return;
        try
        {
            if (!_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return;
            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _volume = _device.AudioEndpointVolume;
            _volume.NotificationGuid = Ours;
            _volume.OnVolumeNotification += OnVolume;
            Log.Info($"audio: following {_device.FriendlyName}");
        }
        catch (COMException ex)
        {
            Log.Error("audio: default device", ex);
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

    // Raised on a Windows audio thread.
    private void OnVolume(AudioVolumeNotificationData data)
    {
        var external = data.EventContext != Ours;
        _ui.BeginInvoke(() => Changed?.Invoke(external));
    }

    private static string? Description(string? exe)
    {
        if (exe is null) return null;
        try
        {
            return FileVersionInfo.GetVersionInfo(exe).FileDescription;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    // Headphones plugged in, another output chosen: follow the new default.
    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia) _ui.BeginInvoke(Attach);
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) { }
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) { }
    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
}
