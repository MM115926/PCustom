using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Shell;

namespace PCustom.App.Osd;

/// <summary>The bottom-centre indicators: volume and lock keys.</summary>
internal sealed class OsdHost
{
    private readonly AudioWatcher _audio;
    private readonly VolumeOsd _volume;
    private readonly LockKeyOsd _locks = new();
    private readonly LockKeyHook _hook;

    public OsdHost(Dispatcher ui)
    {
        _audio = new AudioWatcher(ui);
        _volume = new VolumeOsd(_audio);
        _audio.Changed += external =>
        {
            // Windows shows its flyout on each volume key: it is tucked away again each time, once
            // more a moment later in case it was not drawn yet.
            if (external) HideNativeFlyout();
            _volume.Changed(external);
        };
        _hook = new LockKeyHook(ui, (vk, on) =>
        {
            Log.Info($"lock key: {LockKeys.Name(vk)} {(on ? "on" : "off")}");
            _locks.Present(LockKeys.Name(vk)!, on);
        });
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

    public void Start()
    {
        _audio.Start();
        _hook.Start();
    }

    public void Stop()
    {
        NativeVolumeFlyout.Restore();
        _hook.Dispose();
        _audio.Dispose();
        _volume.Close();
        _locks.Close();
    }
}
